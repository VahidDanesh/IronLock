using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

// Start-lock, schedule, manage-lock, break, and toast windows.
public partial class MainWindow
{
    private ToastWindow? toast;
    private void Toast(string message)
    {
        if (test) return;
        toast?.Close();
        toast = new(message);
        toast.Show();
    }

    private Window Dialog(string title, FrameworkElement content, double width = 500)
    {
        var w = new Window
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Title = "IronLock",
            Width = width,
            MaxHeight = Math.Min(820, SystemParameters.WorkArea.Height - 36),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = Stack(
                H(title).Space(b: 12), content).Space(20, 16, 20, 16)
            }
        };
        DwmGlassHelper.Attach(w);
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        return w;
    }
    private bool Confirm(string title, string question, string action)
    {
        var yes = Btn(action, null, true);
        var no = Btn("Back");
        var w = Dialog(title, Stack(Text(question, 14, "Dim").Space(b: 22), Columns(10, no, yes)), 420);
        yes.Click += (_, _) => w.DialogResult = true;
        no.Click += (_, _) => w.Close();
        return w.ShowDialog() == true;
    }

    private static int Number(TextBox box, int low, int high, string name)
    {
        if (!int.TryParse(LockDuration.NormalizeDigits(box.Text), out int value) || value < low || value > high)
            throw new ArgumentException($"{name} must be between {low} and {high}.");
        return value;
    }
    // Accept 3:18 PM and 15:18 so older saved times and typed times both work.
    private static int Time(TextBox box)
    {
        string text = LockDuration.NormalizeDigits(box.Text).Trim();
        string[] formats = ["h:mm tt", "hh:mm tt", "h:mmtt", "H:mm", "HH:mm"];
        if (!TimeOnly.TryParseExact(text, formats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var t)
            && !TimeOnly.TryParse(text, System.Globalization.CultureInfo.GetCultureInfo("en-US"),
            System.Globalization.DateTimeStyles.None, out t))
            throw new ArgumentException("Enter a time such as 3:18 PM.");
        return t.Hour * 60 + t.Minute;
    }

    private static string EndPreview(TextBox box)
    {
        try
        {
            var now = DateTime.Now;
            var target = now.Date.AddMinutes(Time(box));
            if (target <= now) target = target.AddDays(1);
            return "Ends at " + ClockLabel(target);
        }
        catch (ArgumentException)
        {
            return "Enter a time such as 3:18 PM.";
        }
    }

    private void StartDialog(BlockProfile profile, ScheduleRule? schedule = null)
    {
        bool weekly = schedule != null;
        var existing = schedule?.Options ?? new LockOptions();
        var pass = existing.Pass ?? new();
        var content = Stack(
            Text(profile.Name, 16, "Accent", true).Space(b: 4),
            Text(RuleCounts(profile), 13, "Dim").Space(b: 10));
        var duration = new DurationInput(durationText, "Lock duration");
        var until = Toggle("End this lock at a set time", false);
        var end = Field(ClockLabel(DateTime.Now.AddHours(1)), 10);
        end.Width = 120;
        end.IsEnabled = false;
        until.Click += (_, _) => { end.IsEnabled = until.IsChecked == true; duration.IsEnabled = !end.IsEnabled; };
        CheckBox[] days = [];
        var begin = Field(FormatMinute(schedule?.Start ?? 540), 10);
        var finish = Field(FormatMinute(schedule?.End ?? 780), 10);
        begin.Width = finish.Width = 120;
        var protect = Toggle("Protect edits from five minutes before start", schedule?.Protect ?? true);
        if (weekly)
        {
            days = Enumerable.Range(0, 7).Select(i => Toggle("", (schedule!.Days & (1 << i)) != 0)).ToArray();
            void Mark(int mask) { for (int i = 0; i < 7; i++) days[i].IsChecked = (mask & (1 << i)) != 0; }
            content.Children.Add(Wrap(
                Btn("Weekdays", () => Mark(62)).Space(r: 6, b: 8),
                Btn("Weekend", () => Mark(65)).Space(r: 6, b: 8),
                Btn("Every day", () => Mark(127)).Space(b: 8)).Space(b: 4));
            content.Children.Add(Columns(7, days.Select((d, i) => Center(Stack(
                Center(Text(Day(i), 12, "Dim", true)).Space(b: 6), d))).ToArray()).Space(b: 10));
            content.Children.Add(Columns(12, Stack(Label("From"), begin), Stack(Label("To"), finish)).Space(t: 6, b: 14));
            content.Children.Add(protect.Space(b: 14));
        }
        var chips = new Dictionary<int, Button>();
        if (!weekly)
        {
            content.Children.Add(Label("How long"));
            content.Children.Add(duration);
            foreach (var (label, m) in new (string, int)[] { ("30 min", 30), ("1 hr", 60), ("2 hr", 120), ("4 hr", 240), ("10 hr", 600) })
            {
                var b = Btn(label, () => duration.Text = m.ToString());
                b.Padding = new(3, 6, 3, 6);
                chips.Add(m * 60, b);
            }
            content.Children.Add(Columns(7, chips.Values.ToArray()).Space(t: 6));
            var preview = Text("", 13, "Dim").Space(t: 6, b: 8);
            void Preview()
            {
                int value = duration.Seconds;
                bool useEnd = until.IsChecked == true;
                preview.Text = useEnd ? EndPreview(end) : value == 0 ? "Tap a length, or type minutes such as 30" :
                    "Locks for " + TimerView.Time(value * 1000L);
                preview.Foreground = Brush(!useEnd && value == 0 ? "Amber" : "Dim");
                foreach (var (time, b) in chips)
                {
                    bool selected = !useEnd && value == time;
                    b.Background = Brush(selected ? "Selected" : "Hover");
                    b.Foreground = Brush(selected ? "Ink" : "Dim");
                    b.BorderBrush = Brush(selected ? "Accent" : "Line");
                }
            }
            duration.TextChanged += (_, _) => Preview();
            end.TextChanged += (_, _) => Preview();
            until.Click += (_, _) => Preview();
            Preview();
            content.Children.Add(preview);
        }
        int selectedTier = (int)existing.Tier;
        var tierButtons = new Button[3];
        var tierHints = new TextBlock[3];
        for (int i = 0; i < 3; i++)
        {
            var tier = (Tier)i;
            var hint = Text(TierHint(tier), 12, TierTextColor(tier), true);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Name = "LockHint" + i;
            tierHints[i] = hint;
            var card = new Button
            {
                Content = Stack(Text(TierName(tier), 14, "Ink", true), hint.Space(t: 3)),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new(10, 8, 10, 8),
                BorderThickness = new(2),
                Name = i == 0 ? "LockStrength" : "LockStrength" + i
            };
            tierButtons[i] = card;
        }
        var emergency = Toggle("Allow an emergency unlock after a 5-minute wait", existing.Emergency);
        var frozen = Field("", 4);
        frozen.Name = "FrozenConfirm";
        var frozenConfirm = Stack(Label("Type LOCK to confirm Freeze"), frozen).Space(b: 6);
        var warning = Text("", 13, "Dim").Space(t: 8, b: 11);
        var enable = Toggle("Allow short breaks during this lock", pass.Minutes > 0);
        var amount = Field((pass.Minutes == 0 ? 30 : pass.Minutes).ToString(), 3);
        var uses = Choice(["Single use", "2 uses", "3 uses"], pass.Uses - 1);
        var cooldown = Field(pass.CooldownMinutes.ToString(), 4);
        var guard = Toggle("Wait 10 seconds before a break starts", pass.Guard);
        var net = Toggle("Do not count break time against the lock", pass.NetFocus);
        var quick = Columns(7, new[] { 15, 30, 45, 60 }.Select(m => Btn(m + " min", () => amount.Text = m.ToString())).ToArray());
        var passPanel = Stack(Text("Break length", 13, "Dim").Space(b: 6), quick.Space(b: 11),
            Columns(9, Stack(Label("Break length in minutes"), amount), Stack(Label("Breaks allowed"), uses), Stack(Label("Minutes between breaks"), cooldown)),
            guard.Space(t: 13), net.Space(t: 11)).Space(t: 12);
        var moreOpen = existing.Emergency || pass.Minutes > 0;
        var more = Toggle("More options", moreOpen);
        var extra = Stack();
        if (!weekly)
        {
            extra.Children.Add(until.Space(b: 6));
            extra.Children.Add(Stack(Label("End time"), end).Space(b: 10));
        }
        extra.Children.Add(emergency.Space(b: 6));
        extra.Children.Add(enable.Space(t: 4));
        extra.Children.Add(passPanel);
        extra.Visibility = moreOpen ? Visibility.Visible : Visibility.Collapsed;
        more.Click += (_, _) => extra.Visibility = more.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        content.Children.Add(Label("How strict"));
        content.Children.Add(Columns(8, tierButtons[0], tierButtons[1], tierButtons[2]));
        content.Children.Add(warning);
        content.Children.Add(frozenConfirm);
        content.Children.Add(more.Space(t: 2, b: 6));
        content.Children.Add(extra);
        void Update()
        {
            bool weeklyUsed = LockTimerStateMachine.FrozenBreakUsed(state, DateTime.Now);
            warning.Text = selectedTier switch
            {
                0 => "You can end this lock after a confirmation.",
                1 => "Hard lock: add rules or time. Cannot cancel.",
                _ => weeklyUsed
                    ? "Freeze: cannot cancel. Break Off. Max 24 hours. Type LOCK."
                    : "Freeze: cannot cancel. Break On, 5 min this week. Type LOCK."
            };
            tierHints[2].Text = TierHint(Tier.Frozen, weeklyUsed);
            for (int i = 0; i < 3; i++)
            {
                bool on = selectedTier == i;
                tierButtons[i].Background = Brush(on ? "Selected" : "Hover");
                tierButtons[i].BorderBrush = Brush(on ? "Accent" : TierColor((Tier)i));
            }
            emergency.Visibility = selectedTier == 1 ? Visibility.Visible : Visibility.Collapsed;
            frozenConfirm.Visibility = selectedTier == 2 ? Visibility.Visible : Visibility.Collapsed;
            enable.Visibility = selectedTier == 2 ? Visibility.Collapsed : Visibility.Visible;
            passPanel.Visibility = selectedTier != 2 && enable.IsChecked == true
                ? Visibility.Visible : Visibility.Collapsed;
            cooldown.IsEnabled = uses.SelectedIndex != 0;
        }
        Update();
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            tierButtons[i].Click += (_, _) => { selectedTier = index; Update(); };
        }
        enable.Click += (_, _) => Update(); uses.SelectionChanged += (_, _) => Update();
        var error = Text("", 13, "Red");
        error.Visibility = Visibility.Collapsed;
        var ok = Btn(weekly ? "Save schedule" : client.Local ? "Start simulation" : "Start lock", null, true, "\uE72E");
        ok.Name = "ConfirmLock";
        content.Children.Add(Text(client.Local ? "Simulation only. No apps or websites will be blocked." :
            "Save your work first. Matching apps can close. Website blocks apply to this computer.", 13, "Amber").Space(t: 10));
        content.Children.Add(error.Space(t: 6));
        content.Children.Add(ok.Space(t: 6));
        var w = Dialog(weekly ? "Weekly focus hours" : "Start a focus lock", content, 560);
        ok.Click += async (_, _) =>
        {
            try
            {
                ok.IsEnabled = false;
                var level = (Tier)selectedTier;
                Allowance? config = enable.IsChecked == true && level != Tier.Frozen ? new(Number(amount, 5, 120, "Allowance"), uses.SelectedIndex + 1,
                    uses.SelectedIndex == 0 ? 0 : Number(cooldown, 0, 1440, "Cooldown"), guard.IsChecked == true, net.IsChecked == true) : null;
                int totalSeconds = 3600;
                if (!weekly)
                {
                    if (until.IsChecked == true)
                    {
                        var now = DateTime.Now;
                        var target = now.Date.AddMinutes(Time(end));
                        if (target <= now) target = target.AddDays(1);
                        totalSeconds = (int)Math.Ceiling((target - now).TotalSeconds);
                    }
                    else
                    {
                        totalSeconds = duration.Seconds;
                        if (totalSeconds == 0) throw new ArgumentException(LockDuration.InputHint);
                        durationText = duration.Text;
                    }
                    if (level == Tier.Frozen && totalSeconds > LockDuration.FrozenLimit)
                        throw new ArgumentException("Freeze allows up to 24 hours.");
                }
                var opts = new LockOptions(totalSeconds / 60, level, config, level == Tier.Heavy && emergency.IsChecked == true,
                    frozen.Text, Seconds: totalSeconds % 60);
                bool editable = !state.Sessions.Any(x => x.Profile.Id == profile.Id) &&
                    !state.Schedules.Any(r => r.ProfileId == profile.Id && ScheduleEvaluator.Protected(r, DateTime.Now));
                if (!client.Local && editable && profile.Apps.Any(app => app.Hash == null))
                {
                    var apps = await Task.Run(() => InstalledAppScanner.EnrichAll(profile.Apps));
                    if (!apps.SequenceEqual(profile.Apps))
                        await Send(new(Op.SaveProfile, Profile: profile with { Apps = apps }));
                }
                Request request;
                if (weekly)
                {
                    int mask = days.Select((day, index) => day.IsChecked == true ? 1 << index : 0).Sum();
                    request = new(Op.SaveSchedule, Schedule: schedule! with { Days = mask, Start = Time(begin), End = Time(finish), Options = opts, Protect = protect.IsChecked == true });
                }
                else request = new(Op.Start, profile.Id, Options: opts);
                if (await Send(request)) w.Close();
            }
            catch (Exception e) { error.Text = e.Message; error.Visibility = Visibility.Visible; }
            finally { ok.IsEnabled = true; }
        };
        w.ShowDialog();
    }

    private FrameworkElement ExtensionControl(LockSession s, Window? dialog = null)
    {
        var extra = new DurationInput("60", "Time to add");
        var hint = Text("", 12);
        var extend = Btn("Extend");
        extra.ValidateAndPreview(extend, hint, "Minutes, or 1:00:00");
        extend.Click += async (_, _) =>
        {
            int value = extra.Seconds;
            if (value <= 0) return;
            extend.IsEnabled = false;
            extra.IsEnabled = false;
            try
            {
                if (await Send(new(Op.Extend, s.Id, Minutes: value / 60, Seconds: value % 60))) dialog?.Close();
            }
            finally { extend.IsEnabled = extra.IsEnabled = true; }
        };
        return Pair(Columns(8, Stack(Text("Add time", 14, "Ink", true), hint.Space(t: 2)), extra).Space(r: 8), extend);
    }

    private void Manage(LockSession s)
    {
        var confirm = Field("", 4);
        var content = Stack();
        var w = Dialog("Manage lock", content);
        void Run(Request request) { w.Close(); _ = Send(request); }
        content.Children.Add(ExtensionControl(s, w).Space(b: 14));
        if (s.Tier != Tier.Frozen)
        {
            if (s.Tier == Tier.Heavy)
            {
                content.Children.Add(Label("Type LOCK to upgrade to Freeze and forfeit breaks"));
                content.Children.Add(confirm.Space(b: 9));
            }
            var next = s.Tier == Tier.Standard ? Tier.Heavy : Tier.Frozen;
            content.Children.Add(Btn("Upgrade to " + TierName(next), () => Run(new(Op.Upgrade, s.Id, Options: new(Tier: next, Confirmation: confirm.Text)))).Space(b: 9));
        }
        if (s.Bank > 0 && s.Tier != Tier.Frozen) content.Children.Add(Btn("Forfeit remaining allowance", () => Run(new(Op.Forfeit, s.Id))).Space(b: 9));
        if (s.Tier == Tier.Standard)
            content.Children.Add(Btn("End Standard lock", () =>
            {
                w.Close();
                if (Confirm("End lock early?", "All protection for this session will stop.", "End lock"))
                    _ = Send(new(Op.Cancel, s.Id, Text: "CANCEL"));
            }));
        if (s.Emergency)
        {
            var b = Btn(s.EscapeWait > 0 ? "Wait " + TimerView.LiveClock(s.EscapeWait * 1000L) : s.EscapeWait == 0 ? "End lock" : "Emergency challenge", () =>
            {
                w.Close();
                if (s.EscapeWait == 0) _ = Send(new(Op.Escape, s.Id)); else Challenge(s);
            });
            b.IsEnabled = s.EscapeWait <= 0;
            content.Children.Add(b);
        }
        w.ShowDialog();
    }

    private async void Challenge(LockSession s)
    {
        if (!await Send(new(Op.Challenge, s.Id))) return;
        if (state.Sessions.Find(x => x.Id == s.Id)?.Challenge is not string challenge) return;
        var sequence = Text(challenge, 16, "Accent", true);
        sequence.FontFamily = new FontFamily("Consolas");
        var answer = Field("", 120);
        answer.AllowDrop = false;
        DataObject.AddPastingHandler(answer, (_, e) => e.CancelCommand());
        var submit = Btn("Start 5-minute wait", null, true);
        var w = Dialog("Emergency challenge", Stack(Text("Type the characters exactly. After the wait you can end the lock from More.", 14, "Dim"),
            sequence.Space(t: 14, b: 12), answer.Space(b: 15), submit));
        submit.Click += async (_, _) => { if (await Send(new(Op.Answer, s.Id, Text: answer.Text))) w.Close(); };
        w.ShowDialog();
    }

    private async void PassDialog(LockSession s)
    {
        if (!await Send(new(Op.PreparePass, s.Id))) return;
        if (state.Sessions.Find(x => x.Id == s.Id) is { } live) ShowPass(live);
    }

    private void ShowPass(LockSession s)
    {
        var whole = Toggle("Release entire profile", s.Profile.Study);
        var items = LockTimerStateMachine.Items(s.Profile).Where(i => i != "*")
            .Select(i => (key: i, box: Toggle(i.StartsWith("app:") ? i[4..] : i, false).Space(b: 8))).ToArray();
        var list = Stack(items.Select(p => p.box).ToArray());
        var groups = Wrap();
        var scroll = new ScrollViewer { Content = Stack(groups.Space(b: 8), list), MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        bool sending = false;
        var summary = Text("", 13, "Dim");
        var warning = Text("", 13, "Amber");
        var button = Btn("Start break", null, true);
        foreach (var preset in BuiltInPresets.All)
        {
            var keys = preset.Sites.Concat(preset.Apps.Select(x => x.Key)).ToHashSet();
            var matches = items.Where(entry => keys.Contains(entry.key)).ToArray();
            if (matches.Length < 2) continue;
            groups.Children.Add(Link("Select " + preset.Name, () =>
            {
                foreach (var entry in matches) entry.box.IsChecked = true;
                Update();
            }).Space(r: 6, b: 4));
        }
        string[] SelectedItems() => whole.IsChecked == true ? LockTimerStateMachine.Items(s.Profile) :
            items.Where(x => x.box.IsChecked == true).Select(x => x.key).ToArray();
        whole.Click += (_, _) => Update();
        foreach (var item in items) item.box.Click += (_, _) => Update();
        var note = Field("", 180);
        int usesLeft = s.Pass.Uses - s.Uses;
        var w = Dialog("Short break", Stack(Text($"{ShortTime(s.Bank)} remaining · {usesLeft} {(usesLeft == 1 ? "use" : "uses")} left", 14, "Dim"),
            whole.Space(t: 16, b: 14), scroll, summary.Space(t: 10), warning.Space(t: 6),
            Label("What do you need to do? (optional)").Space(t: 14, b: 7), note.Space(b: 15), button));
        var countdown = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        void Update()
        {
            scroll.Visibility = whole.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            var live = state.Sessions.Find(x => x.Id == s.Id);
            var selected = SelectedItems();
            var names = string.Join(", ", selected.Select(k => k.StartsWith("app:") ? k[4..] : k));
            summary.Text = whole.IsChecked == true ? "All rules in this profile" : selected.Length == 0 ?
                "Choose one or more items. Group buttons add to your selection." :
                $"{selected.Length} selected · " + (names.Length > 92 ? names[..90] + "…" : names);
            summary.ToolTip = names;
            warning.Text = PassAccess.Warning(state, s, selected) ?? "";
            warning.Visibility = warning.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            button.IsEnabled = !sending && live?.Guard == 0 && selected.Length > 0;
            button.Content = sending ? "Activating…" : live == null ? "Lock ended" : live.Guard > 0 ? $"Wait {live.Guard} {(live.Guard == 1 ? "second" : "seconds")}" : "Activate allowance";
        }
        countdown.Tick += (_, _) => Update(); Update(); countdown.Start();
        button.Click += async (_, _) =>
        {
            if (sending) return;
            var selected = SelectedItems();
            sending = true;
            w.IsEnabled = false;
            Update();
            if (!await Send(new(Op.ActivatePass, s.Id, Items: selected, Text: note.Text)))
            {
                sending = false;
                w.IsEnabled = true;
                Update();
                return;
            }
            if (w.IsVisible) w.Close();
            if (!client.Local) await CheckWebPass(s.Id, selected);
        };
        w.ShowDialog();
        countdown.Stop();
    }

    private async Task CheckWebPass(Guid id, string[] selected)
    {
        var sites = selected.Where(k => k != "*" && !k.StartsWith("app:")).ToArray();
        if (sites.Length == 0) return;
        bool Running() => state.Sessions.Any(s => s.Id == id && s.Released.SequenceEqual(selected));
        // The service saves the pass before its worker reconciles hosts and policy.
        string? pending = null;
        foreach (var delay in new[] { 350, 650, 1200, 1800 })
        {
            await Task.Delay(delay);
            if (!IsLoaded || !Running()) return;
            var blocked = sites.FirstOrDefault(site => state.Sessions.Any(s => s.Effective.Blocks(site)));
            if (blocked != null) { Toast($"Another lock still blocks {blocked.Split('/')[0]}."); return; }
            pending = await Task.Run(() => PassAccess.Pending(sites));
            if (!IsLoaded || !Running()) return;
            if (pending == null)
            {
                Toast("Pass active. Reload the page. If it stays blocked, restart the browser.");
                return;
            }
        }
        Toast("Pass active. " + pending);
    }
}

internal sealed class AllowanceHudWindow : Window
{
    private readonly TextBlock label = Text("", 14, "Green", true);
    private int last = int.MaxValue;
    public AllowanceHudWindow(Action relock)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false;
        Width = 410; Height = 66;
        Left = SystemParameters.WorkArea.Right - Width - 20;
        Top = SystemParameters.WorkArea.Top + 20;
        Content = Surface(Pair(label, Btn("Re-lock now", relock)), 12);
        MouseLeftButtonDown += (_, _) => DragMove();
        DwmGlassHelper.Attach(this);
    }
    public bool Update(LockSession s)
    {
        string target = s.Released.Length == 1 ? s.Released[0].Replace("app:", "") : s.Profile.Name;
        if (target.Length > 17) target = target[..15] + "…";
        label.Text = $"{target}  ·  {TimerView.LiveClock(s.PassLeft * 1000L)}";
        label.ToolTip = string.Join("\n", s.Released.Select(x => x == "*" ? "Study mode" : x.Replace("app:", "")));
        label.Foreground = Brush(s.PassLeft <= 60 ? "Red" : s.PassLeft <= 300 ? "Amber" : "Green");
        bool warn = last > 60 && s.PassLeft <= 60;
        last = s.PassLeft;
        return warn;
    }
}

internal sealed class ToastWindow : Window
{
    public ToastWindow(string text) : this(
        Pair(Text(text, 14, "Ink", true).Space(r: 9), Glyph("\uE72E", 18, "Accent")), 4, 24)
    { }

    // Leave the bottom slot free for lock and allowance notices.
    public ToastWindow(long minutes) : this(
        Pair(Stack(Text("Focus reminder", 13, "Accent", true),
            Text($"{minutes} {(minutes == 1 ? "minute" : "minutes")} of continuous Focus", 16, "Ink", true).Space(t: 4, r: 8)),
            Glyph("\uE916", 22, "Accent")), 7, 128)
    { }

    private ToastWindow(FrameworkElement content, int seconds, int bottom)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Topmost = true; ShowActivated = false; ShowInTaskbar = false;
        Width = 382;
        Left = SystemParameters.WorkArea.Right - Width - 22;
        Content = Surface(content, 18);
        DwmGlassHelper.Attach(this);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => Close();
        Loaded += (_, _) => { Top = SystemParameters.WorkArea.Bottom - ActualHeight - bottom; t.Start(); };
        Closed += (_, _) => t.Stop();
    }
}
