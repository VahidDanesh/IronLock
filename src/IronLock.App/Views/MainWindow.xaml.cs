using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using static IronLock.App.Ui;

namespace IronLock.App;

// Main window shell: navigation, dashboard, and the once-a-second refresh.
// Dialogs, profiles, schedule, and the self-test live in the other MainWindow partial files.
public partial class MainWindow : Window
{
    private readonly PipeClientService client;
    private readonly ActivityTracker activity;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly bool test;
    private volatile State state = new();
    private Guid current;
    private Guid selectedSession;
    private int page;
    private bool busy, online, observing;
    private string signature = "";
    private string? webSignature;
    private string lastHealth = "";
    private long? lastNotice;

    private const uint ForcePolicyRefresh = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("userenv.dll")]
    private static extern bool RefreshPolicyEx(bool machine, uint options);

    private static void BroadcastPolicyChange()
    {
        // IronLock.Service runs in Session 0 where HWND_BROADCAST does not reach
        // desktop browsers. Chrome also ignores non-forced refreshes and raw
        // WM_SETTINGCHANGE alone; RefreshPolicyEx(true, RP_FORCE) reloads URLBlocklist.
        try { SendMessageTimeout(new(0xffff), 0x1a, IntPtr.Zero, "Policy", 2, 250, out _); }
        catch (Exception) { }
        try { RefreshPolicyEx(true, ForcePolicyRefresh); }
        catch (Exception) { }
    }

    private static string WebFingerprint(State snapshot) => string.Join('|',
        snapshot.Sessions.Select(s => s.Effective)
            .Select(p => $"{p.Study}:{string.Join(',', p.Sites)}:{string.Join(',', p.Exceptions)}"));
    private TimerRing? ring;
    private string durationText = "60";
    private TextBlock? allowance;
    private readonly DashboardViewModel dashboard = new();
    private readonly Dictionary<Guid, TextBlock> times = [];
    private readonly Dictionary<Guid, BudgetMeter> budgetMeters = [];
    private readonly Dictionary<Guid, TextBlock> budgetUsed = [];
    private readonly Dictionary<Guid, AllowanceHudWindow> huds = [];
    private BlockProfile? draft;
    private int section;
    private int rulesPage;
    private int historyPage;
    private bool morePresets;
    private bool compactLayout;
    private const int TimerPage = 4, UsagePage = 5, SettingsPage = 6;
    internal bool CompactLayout => ActualWidth > 0 && (ActualWidth < 1180 || ActualHeight < 800);
    private bool PersonalPage => page is TimerPage or UsagePage;
    private readonly string[] titles = ["Dashboard", "Profiles", "Schedule", "Analytics", "Timer", "Usage", "Settings"];
    private readonly string[] icons = ["\uE80F", "\uE8B7", "\uE787", "\uE9D2", "\uE916", "\uE9F9", "\uE713"];
    private BlockProfile Selected => state.Profiles.Find(x => x.Id == current) ?? state.Profiles[0];
    private bool HasUnsaved => draft != null && (draft.Id != Selected.Id || !draft.Equals(Selected));
    private bool ConfirmDiscard() => !HasUnsaved || Confirm("Discard unsaved changes?",
        "This profile has edits that are not saved yet.", "Discard");
    private LockSession? Active => state.Sessions.Find(x => x.Id == selectedSession && x.Profile.Id == Selected.Id)
        ?? state.Sessions.Find(x => x.Profile.Id == Selected.Id);

    internal MainWindow(PipeClientService client, bool test)
    {
        this.client = client;
        this.test = test;
        InitializeComponent();
        activity = new ActivityTracker(client.Local);
        DataContext = dashboard;
        DwmGlassHelper.Attach(this, false);
        MaxHeight = SystemParameters.WorkArea.Height;
        Height = Math.Min(Height, MaxHeight);
        void Caption(string icon, string hint, Action action)
        {
            var b = Btn("", action);
            b.ToolTip = hint;
            b.Content = Glyph(icon, 11);
            b.Background = b.BorderBrush = Brushes.Transparent;
            b.Width = 44; b.Height = 32;
            WindowButtons.Children.Add(b);
        }
        Caption("\uE921", "Minimize", () => WindowState = WindowState.Minimized);
        Caption("\uE922", "Maximize or restore", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        Caption("\uE8BB", "Minimize to tray", Hide);
        Closing += (_, e) => { if (!test) { e.Cancel = true; Hide(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        SizeChanged += (_, _) =>
        {
            bool next = CompactLayout;
            RailColumn.Width = new GridLength(next ? 168 : 196);
            PagePad.Margin = next ? new Thickness(16, 0, 16, 4) : new Thickness(22, 0, 22, 12);
            if (next == compactLayout) return;
            compactLayout = next;
            if (online || PersonalPage) Draw();
        };
        Navigate(0);
        if (!test)
        {
            timer.Tick += async (_, _) =>
            {
                if (activity.PollReminder() is long minutes)
                    new ToastWindow(minutes).Show();
                await Refresh();
            };
            timer.Start();
            _ = Refresh();
        }
    }

    private async Task Refresh()
    {
        if (busy) return;
        busy = true;
        try
        {
            var next = await client.Send(new(Op.Status));
            Accept(next, false);
            if (!client.Local && !observing && (state.Sessions.Any(x => x.Effective.Study || x.Effective.Sites.Length > 0) || state.Budgets.Count > 0))
                _ = Observe(next);
        }
        catch (Exception ex) { Offline(ex.Message); }
        finally { busy = false; }
    }

    private async Task Observe(State snapshot)
    {
        observing = true;
        try
        {
            var result = await Task.Run(() => BrowserTabSweeper.Observe(snapshot, () =>
            {
                try { return client.Send(new(Op.Status)).GetAwaiter().GetResult(); }
                catch (Exception) { return state; }
            }));
            if (snapshot.Budgets.Count > 0) await client.Send(new(Op.Foreground, Items: result.Profiles));
            if (result.Closed) await client.Send(new(Op.TabBlocked));
        }
        catch (Exception) { /* regular heartbeat reports transport failures */ }
        finally { observing = false; }
    }

    private void Offline(string message)
    {
        online = false;
        activity.SetLockTimes(null);
        dashboard.SetOffline();
        ServiceDot.Fill = Brush("Red");
        Problem.Text = message;
        Banner.Visibility = Visibility.Visible;
        Body.IsEnabled = HeaderAction.IsEnabled = PersonalPage;
    }

    private void Accept(State next, bool redraw)
    {
        if (!online) { redraw = true; current = next.Sessions.FirstOrDefault()?.Profile.Id ?? next.Profiles[0].Id; }
        state = next;
        activity.Boot = next.Boot;
        _ = activity.ObserveLocks(next);
        online = true;
        Body.IsEnabled = HeaderAction.IsEnabled = true;
        bool ok = string.IsNullOrEmpty(next.Health);
        dashboard.Update(next, client.Local, client.UserMode);
        ServiceDot.Fill = Brush(client.Local || client.UserMode || !ok ? "Amber" : "Green");
        Problem.Text = next.Health;
        Banner.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        if (!test && !ok && next.Health != lastHealth) Toast(next.Health);
        lastHealth = next.Health;
        string nextWeb = WebFingerprint(next);
        if (!test && !client.Local && !client.UserMode && webSignature != null && webSignature != nextWeb)
            _ = Task.Run(BroadcastPolicyChange);
        webSignature = nextWeb;
        string fingerprint = string.Join('|', state.Sessions.Select(s => $"{s.Id}{s.ActivePass}{s.EscapeWait == 0}{s.Cooldown == 0}"));
        if (redraw || fingerprint != signature)
        {
            signature = fingerprint;
            if (!PersonalPage) Draw();
        }
        if (lastNotice != null && lastNotice != next.NoticeId && !test) Toast(next.Notice);
        lastNotice = next.NoticeId;
        if (Active is { } s)
        {
            ring?.Update(s.Remaining, s.Duration);
            if (allowance != null) allowance.Text = PassText(s);
        }
        foreach (var session in state.Sessions)
        {
            if (times.TryGetValue(session.Id, out var text)) text.Text = TimerView.LiveClock(session.Remaining * 1000L);
            if (!session.ActivePass || test) continue;
            if (!huds.TryGetValue(session.Id, out var hud))
            {
                huds.Add(session.Id, hud = new AllowanceHudWindow(() => _ = Send(new(Op.Relock, session.Id))));
                hud.Show();
            }
            if (hud.Update(session)) Toast("One minute left. Save your work before IronLock re-locks.");
        }
        foreach (var key in huds.Keys.Where(k => !state.Sessions.Any(x => x.Id == k && x.ActivePass)).ToArray())
        { huds[key].Close(); huds.Remove(key); }
        foreach (var b in state.Budgets)
        {
            if (times.TryGetValue(b.Id, out var t)) t.Text = CapLeft(b.Minutes * 60 - b.Used);
            if (budgetUsed.TryGetValue(b.Id, out var used)) used.Text = CapUsed(b.Used, b.Minutes);
            if (budgetMeters.TryGetValue(b.Id, out var meter)) meter.Update(b.Used, b.Minutes);
        }
    }

    private async Task<bool> Send(Request r, Action? onSuccess = null)
    {
        try
        {
            var next = await client.Send(r);
            onSuccess?.Invoke();
            Accept(next, true);
            return true;
        }
        catch (Exception ex)
        {
            if (ex is IOException) Offline(ex.Message);
            if (test) throw;
            Toast(ex.Message);
            return false;
        }
    }

    private void Navigate(int index)
    {
        page = index;
        if (index != 1) { section = 0; rulesPage = 0; }
        historyPage = 0;
        Scroller.ScrollToTop();
        Draw();
    }

    private void Draw()
    {
        if (PresetReorder.Dragging) return;
        ring = null; allowance = null; times.Clear(); budgetMeters.Clear(); budgetUsed.Clear();
        Nav.Children.Clear();
        Body.IsEnabled = HeaderAction.IsEnabled = online || PersonalPage;
        foreach (int i in new[] { 0, 1, 2, TimerPage, 3, UsagePage, SettingsPage })
        {
            int index = i;
            var b = Btn("", () => Navigate(index)).Space(b: 6);
            var color = i == page ? "Ink" : "Dim";
            b.Content = Row(Glyph(icons[i], 15, color).Space(r: 10), Text(titles[i], 13, color));
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Padding = new(10, 7, 10, 7);
            b.Background = i == page ? Brush("Selected") : Brushes.Transparent;
            b.BorderBrush = Brushes.Transparent;
            if (i == SettingsPage) Nav.Children.Add(Line().Space(8, 10, 8, 12));
            Nav.Children.Add(b);
        }
        Heading.Text = titles[page];
        Subtitle.Visibility = CompactLayout ? Visibility.Collapsed : Visibility.Visible;
        Subtitle.Text = page switch
        {
            0 => "Choose what to block, then start a lock.",
            1 => "Add the apps and websites this profile should block.",
            2 => "Lock a profile on a timetable, or cap how long its apps can stay open.",
            3 => "Your focus history, stored only on this computer.",
            TimerPage => "Start Focus when you begin. Stop Focus to start a break.",
            UsagePage => "Optional local totals. Recording stays off until you turn it on.",
            _ => "Personalize IronLock and review how protection works."
        };
        HeaderAction.Content = null;
        Body.Content = page switch
        {
            0 => Dashboard(),
            1 => Profiles(),
            2 => Schedule(),
            3 => Analytics(),
            TimerPage => new TimerView(activity),
            UsagePage => new UsageView(activity, () => Confirm("Clear usage history?",
                "Delete all recorded app and website totals on this device? Timer logs, locks and daily limits will stay unchanged.", "Clear history")),
            _ => Settings()
        };
    }

    internal void ShowWelcome()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "welcome.txt");
        if (File.Exists(path)) return;
        var start = Btn("Choose what to block", () => Navigate(1), true);
        var w = Dialog("Welcome to IronLock", Stack(
            Text("IronLock stays on this computer. No account. Nothing is uploaded.", 14, "Dim").Space(b: 12),
            Text("Focus, Gaming, and Strict Study start with the social media presets on. Shopping starts off. You can turn any of them on or off.", 14, "Dim").Space(b: 12),
            Text("Save your work first. A lock can close matching apps.", 14, "Dim").Space(b: 18),
            start), 520);
        start.Click += (_, _) => w.Close();
        w.ShowDialog();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "shown");
    }

    internal void StopTracking()
    {
        timer.Stop();
        activity.Dispose();
    }

    private ComboBox ProfilePicker()
    {
        var picker = Choice(state.Profiles.Select(p => p.Name + (state.Sessions.Any(s => s.Profile.Id == p.Id) ? " (locked)" : "")), state.Profiles.IndexOf(Selected));
        System.Windows.Automation.AutomationProperties.SetName(picker, "Profile");
        picker.MinWidth = 220;
        picker.MaxWidth = 320;
        bool picking = false;
        picker.SelectionChanged += (_, _) =>
        {
            if (picking || picker.SelectedIndex < 0 || picker.SelectedIndex >= state.Profiles.Count) return;
            var next = state.Profiles[picker.SelectedIndex];
            if (next.Id == current) return;
            if (!ConfirmDiscard())
            {
                picking = true;
                picker.SelectedIndex = state.Profiles.FindIndex(p => p.Id == current);
                picking = false;
                return;
            }
            current = next.Id;
            draft = null;
            rulesPage = 0;
            Draw();
        };
        return picker;
    }

    private string PassText(LockSession session)
    {
        if (session.Tier == Tier.Frozen)
        {
            if (session.ActivePass) return "Break On · " + TimerView.LiveClock(session.PassLeft * 1000L);
            if (LockTimerStateMachine.CanUse(state, session, DateTime.Now)) return "Break On · 5 min";
            return "Break Off · used";
        }
        return session.ActivePass ? "Active, " + TimerView.LiveClock(session.PassLeft * 1000L) :
            session.Cooldown > 0 ? "Ready in " + TimerView.LiveClock(session.Cooldown * 1000L) : session.Bank > 0 ? ShortTime(session.Bank) + " available" : session.Pass.Minutes == 0 ? "No pass" : "Exhausted";
    }

    private FrameworkElement Dashboard()
    {
        HeaderAction.Content = ProfilePicker();
        var s = Active;
        var p = s?.Profile ?? Selected;
        var body = Stack();
        if (HasUnsaved)
            body.Children.Add(Surface(Pair(Stack(H("Unsaved profile changes"),
                Text("Save them on Profiles before you rely on this lock.", 13, "Dim").Space(t: 6)),
                Btn("Review changes", () => Navigate(1), true)), 16).Space(b: 16));
        if (p.Empty && s == null)
            body.Children.Add(Surface(Pair(Stack(H("Nothing blocked yet"),
                Text("Add the apps and websites you want to lock, then start a short Standard session.", 13, "Dim").Space(t: 6)),
                Btn("Set up Focus", () => Navigate(1), true)), 16).Space(b: 16));
        var left = Stack(H("Lock timer"));
        ring = new(s, s?.Remaining ?? 0, morePresets ? (CompactLayout ? 132 : 148) : CompactLayout ? 188 : 248);
        var controls = Stack();
        if (s == null)
        {
            var duration = new DurationInput(durationText, "Custom duration");
            var hint = Text("", 12);
            var caption = Stack(Text("Custom duration", 14, "Ink", true), hint.Space(t: 2));
            controls.Children.Add(Columns(12, caption, duration).Space(b: 11));
            var options = new Dictionary<int, Button>();
            foreach (var (label, m) in new (string, int)[] { ("30 min", 30), ("1 hr", 60), ("2 hr", 120), ("4 hr", 240), ("10 hr", 600) })
            {
                var b = Btn(label, () => duration.Text = m.ToString());
                b.Padding = new(3, 9, 3, 9);
                options.Add(m * 60, b);
            }
            controls.Children.Add(Columns(7, options.Values.ToArray()).Space(b: 12));
            var engage = Btn("Start lock", () =>
            {
                if (HasUnsaved) { Toast("Save this profile before you start a lock."); Navigate(1); return; }
                if (p.Empty) { Toast("Add at least one app or website in Profiles first."); Navigate(1); return; }
                StartDialog(p);
            }, true, "\uE72E");
            duration.ValidateAndPreview(engage, hint, "Minutes, or 1:00:00", seconds =>
            {
                durationText = duration.Text;
                ring?.Update(seconds, seconds);
                foreach (var (time, b) in options)
                {
                    bool selected = seconds == time;
                    b.Background = Brush(selected ? "Selected" : "Hover");
                    b.Foreground = Brush(selected ? "Ink" : "Dim");
                    b.BorderBrush = Brush(selected ? "Ink" : "Line");
                }
            });
            engage.Height = CompactLayout ? 36 : 45;
            controls.Children.Add(engage);
        }
        else
        {
            controls.Children.Add(ExtensionControl(s).Space(b: 10));
            controls.Children.Add(Columns(7, Btn("+15 min", () => _ = Send(new(Op.Extend, s.Id, Minutes: 15))),
                Btn("+30 min", () => _ = Send(new(Op.Extend, s.Id, Minutes: 30))), Btn("More", () => Manage(s))).Space(b: 12));
            allowance = Text(PassText(s), 13, "Dim");
            var pass = Btn(s.ActivePass ? "Re-lock now" : "Take a break", () =>
            {
                if (s.ActivePass) _ = Send(new(Op.Relock, s.Id)); else PassDialog(s);
            }, true);
            pass.IsEnabled = s.ActivePass || LockTimerStateMachine.CanUse(state, s, DateTime.Now);
            controls.Children.Add(Pair(Stack(Text("Short break", 14, "Ink", true), allowance), pass));
        }
        if (morePresets) left.Children.Add(Columns(20, Center(ring), controls));
        else
        {
            left.Children.Add(Center(ring).Space(t: 2, b: 4));
            left.Children.Add(controls);
        }

        var right = Stack(Pair(H("Quick presets"), Link("Edit profile", () => Navigate(1))).Space(b: 9));
        var order = PresetOrder.Load();
        int visible = morePresets ? order.Length : Math.Min(5, order.Length);
        var presetList = new StackPanel();
        var presetGrid = new Grid();
        if (morePresets)
        {
            presetGrid.ColumnDefinitions.Add(new());
            presetGrid.ColumnDefinitions.Add(new() { Width = new(10) });
            presetGrid.ColumnDefinitions.Add(new());
            for (int r = 0; r < (visible + 1) / 2; r++) presetGrid.RowDefinitions.Add(new());
        }
        var presetRows = new List<Border>();
        var presetToggles = new List<CheckBox>();
        for (int i = 0; i < visible; i++)
        {
            var preset = order[i];
            var source = draft != null && draft.Id == Selected.Id ? draft : p;
            var enabled = preset.Selected(source);
            var toggle = Toggle(enabled ? "On" : "Off", enabled);
            toggle.IsEnabled = !(s != null && enabled);
            toggle.ToolTip = enabled ? preset.Name + " is blocked" : "Turn on to block " + preset.Name;
            toggle.Click += async (_, _) =>
            {
                toggle.IsEnabled = false;
                var added = await PresetChange(source, preset, !enabled);
                if (s != null)
                {
                    if (!await Send(new(Op.Add, s.Id,
                        new() { Apps = added.Apps.Where(x => preset.Apps.Any(a => a.Key == x.Key)).ToArray(), Sites = preset.Sites }))) Draw();
                    return;
                }
                if (HasUnsaved) { draft = added; Draw(); return; }
                if (!await Send(new(Op.SaveProfile, Profile: added), () => draft = null)) Draw();
            };
            var grip = new Border
            {
                Width = morePresets ? 22 : 28,
                Height = morePresets ? 28 : 34,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag to reorder",
                VerticalAlignment = VerticalAlignment.Center,
                Child = Glyph("\uE784", morePresets ? 14 : 16, "Dim")
            };
            var caption = preset.Name == "YouTube Shorts" ? "Shorts path only, videos stay open" :
                preset.Name == "YouTube videos" ? "All videos, Shorts, and youtu.be" :
                preset.Name == "X / Twitter" ? "App, site, and short links" :
                preset.Name == "Shopping" ? "Main stores, sites and apps" : "App and website";
            var name = preset.Name + (preset.Name == "YouTube Shorts" ? " only" : "");
            FrameworkElement item;
            if (morePresets)
            {
                var title = Text(name, 13, "Ink", true);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.None;
                title.ToolTip = caption;
                title.VerticalAlignment = VerticalAlignment.Center;
                item = Row(grip.Space(r: 4), Logo(PresetOrder.LogoIndex(preset), 24).Space(r: 8), title);
            }
            else item = Row(grip.Space(r: 8), Logo(PresetOrder.LogoIndex(preset)).Space(r: 12),
                Stack(Text(name, 15, "Ink", true), Text(caption, 13, "Dim").Space(t: 3)));
            var row = new Border
            {
                Child = Pair(item, toggle),
                Tag = preset.Name,
                Padding = morePresets ? new(4, 4, 4, 4) : new(6, 5, 6, 5),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll
            };
            presetRows.Add(row);
            presetToggles.Add(toggle);
            if (morePresets)
            {
                Grid.SetRow(row, i / 2);
                Grid.SetColumn(row, (i % 2) * 2);
                presetGrid.Children.Add(row);
            }
            else presetList.Children.Add(row);
        }
        if (morePresets)
        {
            PresetReorder.AttachDrop(presetRows, presetToggles, names =>
            {
                PresetOrder.SaveVisible(order, names, visible);
                Draw();
            });
            right.Children.Add(presetGrid);
        }
        else
        {
            PresetReorder.Attach(presetList, presetRows, presetToggles, names =>
                PresetOrder.SaveVisible(order, names, visible));
            right.Children.Add(presetList);
        }
        if (order.Length > 5)
        {
            right.Children.Add(Line());
            right.Children.Add(Btn(morePresets ? "Hide extra presets" : $"More presets ({order.Length - 5})", () => { morePresets = !morePresets; Draw(); }).Space(t: 8));
        }
        right.Children.Add(Line());
        var rules = draft != null && draft.Id == Selected.Id ? draft : p;
        right.Children.Add(Pair(Text(RuleCounts(rules), 13, "Dim"), Link("Add rules", () => Navigate(1))).Space(t: 12));
        if (morePresets)
        {
            body.Children.Add(Surface(left));
            body.Children.Add(Surface(right).Space(t: 10));
        }
        else body.Children.Add(Columns(18, Surface(left), Surface(right)));
        FrameworkElement? capCard = null;
        if (state.Budgets.Find(b => b.ProfileId == Selected.Id) is { } cap)
        {
            int leftSeconds = Math.Max(0, cap.Minutes * 60 - cap.Used);
            times[cap.Id] = Text(CapLeft(leftSeconds), 22, "Ink", true);
            budgetMeters[cap.Id] = new BudgetMeter();
            budgetMeters[cap.Id].Update(cap.Used, cap.Minutes);
            budgetUsed[cap.Id] = Text(CapUsed(cap.Used, cap.Minutes), 13, "Dim");
            capCard = Surface(Stack(
                Pair(H("Daily cap"), Link("Change", () => Navigate(2))).Space(b: 6),
                Pair(times[cap.Id], Text(cap.Minutes + " minutes a day", 13, "Dim")),
                budgetMeters[cap.Id].Space(t: 8, b: 6),
                budgetUsed[cap.Id]));
        }
        foreach (var other in state.Sessions.Where(x => x.Id != s?.Id))
        {
            times[other.Id] = Text(TimerView.LiveClock(other.Remaining * 1000L), 15, "Amber", true);
            body.Children.Add(Surface(Pair(Row(Text(other.Profile.Name, 15, "Ink", true).Space(r: 15), times[other.Id]),
                Link("View lock", () => { current = other.Profile.Id; selectedSession = other.Id; Draw(); })), 14).Space(t: 10));
        }
        TextBlock Counter(string binding)
        {
            var text = Text("", 22, "Ink", true);
            text.SetBinding(TextBlock.TextProperty, binding);
            return text;
        }
        var today = Stack(
            Pair(H("Today"), Link("View analytics", () => Navigate(3))).Space(b: 8),
            Surface(Columns(18,
                Stack(Text("Lock time", 13, "Dim").Space(b: 4), Counter(nameof(dashboard.FocusTime))),
                Stack(Text("Distractions blocked", 13, "Dim").Space(b: 4), Counter(nameof(dashboard.Attempts))),
                Stack(Text("Focus streak", 13, "Dim").Space(b: 4), Counter(nameof(dashboard.Streak)))), 16));
        if (capCard != null) body.Children.Add(Columns(12, capCard, today).Space(t: 10));
        else
        {
            today.Margin = new(0, 12, 0, 0);
            body.Children.Add(today);
        }
        return body;
    }

    private static string RuleCounts(BlockProfile p) =>
        $"{p.Apps.Length} {(p.Apps.Length == 1 ? "app" : "apps")}, {p.Sites.Length} {(p.Sites.Length == 1 ? "site" : "sites")}";

    private static Border Metric(string glyph, string title, TextBlock value, string color)
    {
        return Surface(Stack(Text(title, 13, "Dim").Space(b: 4), value), 16);
    }

}
