using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

internal sealed class UsageView : StackPanel
{
    private readonly ActivityTracker tracker;
    private readonly Func<State> getState;
    private readonly ComboBox range = Choice(["Today", "Yesterday", "Last 7 days", "Last 30 days", "All time"]);
    private readonly TextBox filter = Field("", 253);
    private readonly Button recording = Btn("Pause");
    private readonly Button clear;
    private readonly ContentControl list = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly TextBlock status = Text("Loading…", 13, "Dim", true);
    private readonly TextBlock privacy = Text("", 12, "Dim");
    private readonly TextBlock error = Text("", 13, "Red");
    private const long OneMinuteMs = 60_000;
    private bool busy;
    private Action<ActivityStore>? queuedEdit;
    private int revision;
    internal UsageReport? Report { get; private set; }

    public UsageView(ActivityTracker tracker, Func<State> getState, Func<bool> confirm)
    {
        this.tracker = tracker;
        this.getState = getState;
        clear = Link("Clear usage", () => { if (confirm()) _ = Refresh(db => db.ClearUsage()); });
        range.Width = 158;
        range.SelectionChanged += (_, _) => { revision++; _ = Refresh(); };
        filter.TextChanged += (_, _) => Render();
        var search = SearchField(filter, "Find an app or domain");
        recording.IsEnabled = clear.IsEnabled = false;
        recording.Click += (_, _) => { if (Report is { } current) _ = Refresh(db => db.SetEnabled(!current.Enabled)); };
        Children.Add(Pair(search.Space(r: 12), Row(range.Space(r: 18), status.Space(r: 12), recording)).Space(b: 10));
        error.Visibility = Visibility.Collapsed;
        Children.Add(error.Space(b: 14));
        Children.Add(list);
        Children.Add(Pair(privacy, clear.Space(l: 14)).Space(2, 8, 0, 0));
        pulse.Tick += async (_, _) => { if (IsVisible) await Refresh(); };
        Loaded += async (_, _) =>
        {
            pulse.Start();
            InstalledAppScanner.EnsurePathCache(() => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); }));
            await Refresh();
        };
        Unloaded += (_, _) => pulse.Stop();
    }

    private async Task Refresh(Action<ActivityStore>? edit = null)
    {
        if (edit != null) recording.IsEnabled = clear.IsEnabled = false;
        if (busy)
        {
            if (edit != null) queuedEdit = edit;
            return;
        }
        busy = true;
        int token = revision;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var (first, last) = range.SelectedIndex switch
            {
                1 => (today.AddDays(-1), today.AddDays(-1)),
                2 => (today.AddDays(-6), today),
                3 => (today.AddDays(-29), today),
                4 => (DateOnly.MinValue, DateOnly.MaxValue),
                _ => (today, today)
            };
            var snapshot = await tracker.Read(db => { edit?.Invoke(db); return db.Usage(first, last); });
            if (token != revision) return;
            bool redraw = Report == null || !Report.Apps.SequenceEqual(snapshot.Apps) ||
                !Report.Sites.SequenceEqual(snapshot.Sites) || Report.Enabled != snapshot.Enabled;
            Report = snapshot;
            recording.Content = snapshot.Enabled ? "Pause" : "Turn on";
            status.Text = snapshot.Enabled ? "●  Recording locally" : "Off";
            status.Foreground = Brush(snapshot.Enabled ? "Green" : "Amber");
            privacy.Text = snapshot.Enabled
                ? "Recording app names and website domains on this computer only. Nothing is uploaded."
                : "Off until you turn it on. Only app names and domains stay on this computer. Nothing is uploaded.";
            if (tracker.SampleError) ShowError();
            else error.Visibility = Visibility.Collapsed;
            if (redraw) Render();
        }
        catch (Exception) { ShowError(); }
        finally
        {
            busy = false;
            recording.IsEnabled = clear.IsEnabled = Report != null;
            if (queuedEdit != null || token != revision)
            {
                var next = queuedEdit;
                queuedEdit = null;
                _ = Refresh(next);
            }
        }
    }

    private void ShowError()
    {
        status.Text = "Unavailable";
        status.Foreground = Brush("Amber");
        error.Text = "Usage recording is unavailable. Lock enforcement continues independently.";
        error.Visibility = Visibility.Visible;
    }

    private static string Display(UsageRow row) => row.Kind == UsageKind.Application ?
        ForegroundTarget.AppName(row.Name) : row.Name;
    private static string Duration(long ms) => ms is > 0 and < 1000 ? "<1s" : TimerView.Time(ms);
    private static Border Badge(UsageRow row, int index)
    {
        if (row.Kind == UsageKind.Application && InstalledAppScanner.IconFor(InstalledAppScanner.CachedPath(row.Name)) is { } img)
        {
            var appIcon = Surface(Center(new Image { Source = img, Width = 20, Height = 20 }), 0, "Hover", 8);
            appIcon.Width = appIcon.Height = 28;
            return appIcon;
        }
        int preset = PresetOrder.LogoIndexFor(row.Name);
        if (preset >= 0) return Logo(preset, 28);
        string title = Display(row);
        string accent = index % 3 == 0 ? "Accent" : index % 3 == 1 ? "Green" : "Amber";
        var icon = Surface(Center(Text(title.Length > 0 ?
            System.Globalization.StringInfo.GetNextTextElement(title).ToUpperInvariant() : "?", 16, accent, true)), 0, "Hover", 10);
        icon.Width = icon.Height = 28;
        return icon;
    }

    private void Render()
    {
        if (Report == null) return;
        list.Content = Columns(16, Group(true, Report.Apps), Group(false, Report.Sites));
    }

    internal static string[] CappedProfilesFor(State state, UsageRow row)
    {
        List<string> matches = [];
        foreach (var b in state.Budgets)
        {
            var profile = state.Profiles.Find(p => p.Id == b.ProfileId);
            if (profile == null) continue;
            bool hit = row.Kind == UsageKind.Application
                ? profile.Apps.Any(a => a.Name.Equals(row.Name, StringComparison.OrdinalIgnoreCase))
                : profile.Blocks(row.Name);
            if (hit) matches.Add(profile.Name);
        }
        return [.. matches];
    }

    private Border Group(bool apps, UsageRow[] source)
    {
        string color = apps ? "Accent" : "Green";
        var heading = Row(Glyph(apps ? "\uECAA" : "\uE774", 18, color).Space(r: 10), H(apps ? "Apps" : "Websites"));
        var section = Stack(Pair(heading, Tag(source.Length.ToString(), color)),
            Text(Duration(source.Sum(x => x.Milliseconds)), 22, "Ink", true).Space(t: 6, b: 2),
            Text(apps ? "Total foreground time" : "Time on identifiable domains", 13, "Dim").Space(b: 8));
        string query = filter.Text.Trim();
        var filtered = source.Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            Display(x).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (filtered.Length == 0)
        {
            section.Children.Add(Line());
            section.Children.Add(Text(query.Length > 0 ? "No matches." : Report?.Enabled != true ?
                "Turn recording on to see local totals. Nothing is uploaded." : apps ?
                "Open an app to start seeing foreground time here." :
                "Visit a site in Chrome, Edge, Firefox or another supported browser. The address bar must be accessible.", 14, "Dim").Space(t: 10, b: 10));
            return Surface(section);
        }
        var rowsPanel = Stack();
        var stateSnapshot = getState();
        var major = query.Length > 0 ? filtered : filtered.Where(x => x.Milliseconds >= OneMinuteMs).ToArray();
        var minor = query.Length > 0 ? [] : filtered.Where(x => x.Milliseconds < OneMinuteMs).ToArray();
        long minorMs = minor.Sum(x => x.Milliseconds);
        long maxMs = Math.Max(1, Math.Max(major.Length > 0 ? major[0].Milliseconds : 0, minorMs));

        void AddRow(FrameworkElement badge, string title, string tooltip, long ms, string[] caps)
        {
            rowsPanel.Children.Add(Line());
            var name = Text(title, 14, "Ink", true);
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.ToolTip = tooltip;
            var left = Row(name);
            if (caps.Length > 0)
            {
                var capTag = Tag("Cap", "Amber").Space(l: 8);
                capTag.ToolTip = "Counts toward daily cap: " + string.Join(", ", caps);
                left.Children.Add(capTag);
            }
            var rail = new Grid { Height = 4, Background = Brush("Line") };
            double share = Math.Clamp((double)ms / maxMs, 0, 1);
            rail.ColumnDefinitions.Add(new() { Width = new(share, GridUnitType.Star) });
            rail.ColumnDefinitions.Add(new() { Width = new(Math.Max(0, 1 - share), GridUnitType.Star) });
            rail.Children.Add(new Border { Background = Brush(apps ? "Primary" : "Green"), CornerRadius = new(2) });
            var line = new DockPanel { ToolTip = tooltip };
            line.Children.Add(badge.Space(r: 10));
            line.Children.Add(Stack(Pair(left, Text(Duration(ms), 13, "Dim", true).Space(l: 5)), rail.Space(t: 5)));
            rowsPanel.Children.Add(line.Space(t: 6, b: 6));
        }

        foreach (var row in major)
            AddRow(Badge(row, row.Name[0]), Display(row), row.Name, row.Milliseconds, CappedProfilesFor(stateSnapshot, row));

        if (minor.Length > 0)
        {
            var tip = string.Join("\n", minor.Take(20).Select(x => $"{Display(x)}  {Duration(x.Milliseconds)}")) +
                (minor.Length > 20 ? $"\n… and {minor.Length - 20} more" : "");
            var icon = Surface(Center(Text("…", 15, "Dim", true)), 0, "Hover", 10);
            icon.Width = icon.Height = 28;
            AddRow(icon, $"Others ({minor.Length})", tip, minorMs, []);
        }
        section.Children.Add(InnerScroll(rowsPanel, 340));
        return Surface(section);
    }
}
