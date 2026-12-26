using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

// Focus and Break timer page. Time() is a finished duration such as 37m. LiveClock() is a running countdown.
internal sealed partial class TimerView : StackPanel
{
    private readonly ActivityTracker tracker;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Dictionary<TextBlock, (TimerSession Session, bool Continuous)> running = [];
    private readonly Dictionary<TimerKind, (TextBlock Today, TextBlock All)> totals = [];
    private readonly TimerHistoryView history = new();
    private FocusReminderView? reminder;
    private long lastSecond = -1;
    private DateOnly lastDay;
    private LockHistory? lastLocks;
    private readonly List<Button> actions = [];
    private readonly TextBlock error = Text("", 13, "Red");
    private bool pending;
    private int page;
    private int logPage;
    internal TimerReport? Report { get; private set; }

    internal TimerView(ActivityTracker tracker)
    {
        this.tracker = tracker;
        Children.Add(Text("Loading timer log…", 14, "Dim"));
        pulse.Tick += (_, _) => { if (IsVisible) UpdateClocks(); };
        Loaded += async (_, _) => { pulse.Start(); await Load(0); };
        Unloaded += (_, _) => pulse.Stop();
    }

    private async Task Load(int index, TimerAction? action = null,
        Func<ActivityStore, long?, Moment, TimerReport>? edit = null)
    {
        if (pending) return;
        pending = true;
        if (categoryPanel != null) categoryPanel.IsEnabled = false;
        foreach (var button in actions) button.IsEnabled = false;
        try
        {
            var when = tracker.Now;
            long? expected = Report?.Active?.Id;
            var snapshot = await tracker.Read(db => edit != null ? edit(db, expected, when) :
                action.HasValue ? db.Switch(action.Value, expected, when) : db.Timers(index));
            if (index != page) logPage = 0;
            page = index;
            Report = snapshot;
            Render(snapshot);
        }
        catch (ArgumentException ex) when (edit != null)
        {
            categoryError.Text = ex.Message;
            categoryError.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            Children.Clear();
            actions.Clear();
            running.Clear();
            Children.Add(error);
            Children.Add(Btn("Reload", () => _ = Load(0)).Space(t: 16));
            error.Text = "The timer log could not be updated. Check local storage and reload this tab.";
            error.Visibility = Visibility.Visible;
        }
        finally
        {
            pending = false;
            if (categoryPanel != null) categoryPanel.IsEnabled = true;
            foreach (var button in actions) button.IsEnabled = true;
        }
    }

    private void UpdateClocks()
    {
        if (Report == null) return;
        var now = tracker.Now;
        var today = DateOnly.FromDateTime(now.Local.Date);
        long second = (Report.Active?.Elapsed(now) ?? 0) / 1000;
        if (lastDay == today && second == lastSecond && lastLocks == tracker.LockTimes) return;
        lastDay = today;
        lastSecond = second;
        lastLocks = tracker.LockTimes;
        reminder?.Update(Report.Active is { Kind: TimerKind.Focus } active ? active.ContinuousElapsed(now) : null);
        foreach (var (label, (session, continuous)) in running)
        {
            string value = LiveClock(continuous ? session.ContinuousElapsed(now) : session.Elapsed(now));
            if (label.Text != value) label.Text = value;
        }
        var snapshot = Report.HistoryAt(now);
        foreach (var (kind, labels) in totals)
        {
            labels.Today.Text = Time(snapshot.On(today)[kind]);
            labels.All.Text = Time(snapshot.AllTime[kind]);
        }
        var categories = Report.CategoriesAt(now);
        var selected = categories.First(c => c.Category.Id == Report.SelectedCategoryId).History;
        topicToday.Text = Time(selected.On(today).FocusMs);
        topicTotal.Text = Time(selected.AllTime.FocusMs);
        history.Update(snapshot, today, lastLocks, categories);
    }

    internal static string Time(long milliseconds)
    {
        long seconds = Math.Max(0, milliseconds / 1000);
        if (seconds < 60) return seconds == 0 ? "0m" : seconds + "s";
        if (seconds < 3600) return seconds / 60 + "m";
        long minutes = seconds / 60 % 60;
        return minutes == 0 ? seconds / 3600 + "h" : $"{seconds / 3600}h {minutes}m";
    }

    internal static string LiveClock(long milliseconds)
    {
        long seconds = Math.Max(0, milliseconds / 1000);
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds / 60 % 60:D2}:{seconds % 60:D2}"
            : $"{seconds / 60}:{seconds % 60:D2}";
    }

    private TextBlock Digits(TimerSession? session, double size, string color, bool continuous = false)
    {
        var ms = continuous ? session?.ContinuousElapsed(tracker.Now) : session?.Elapsed(tracker.Now);
        bool live = session is { Stop: null };
        var clock = Text(live ? LiveClock(ms ?? 0) : Time(ms ?? 0), size, color, true);
        clock.FontFamily = new("Segoe UI");
        clock.TextWrapping = TextWrapping.NoWrap;
        if (session is { Stop: null }) running.Add(clock, (session, continuous));
        return clock;
    }

    private static string TimeOf(DateTimeOffset t) => t.ToString("h:mm:ss tt", CultureInfo.InvariantCulture);
    private static string DayOf(DateTimeOffset t) => t.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    private Border Card(TimerKind kind, TimerSession? session)
    {
        bool focus = kind == TimerKind.Focus;
        bool active = session is { Stop: null };
        var accent = focus ? "Accent" : "Green";
        var icon = Surface(Glyph(focus ? "\uE916" : "\uE823", 19, accent), 10, focus ? "Selected" : "Hover", 12);
        var heading = Pair(Row(icon.Space(r: 12), H(kind.ToString())),
            Tag(active ? "●  Running" : session == null ? "Ready" : "Stopped", active ? accent : "Dim"));
        var time = Center(Digits(active ? session : null, 28, active ? accent : "Ink", true)).Space(t: 1);
        time.Name = kind + "Clock";
        var note = Center(Text(session == null ? (focus ? "Start when you begin working" : "Starts when you stop Focus") :
            active ? CategoryName(session.CategoryId) + " since " + TimeOf(session.Start.Local) : "Last session ended at " + TimeOf(session.Stop!.Value), 12, "Dim")).Space(b: 4);
        note.TextWrapping = TextWrapping.NoWrap;
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        note.ToolTip = note.Text;
        var action = focus ? (active ? TimerAction.StopFocus : TimerAction.StartFocus) :
            (active ? TimerAction.StopBreak : TimerAction.StartBreak);
        var button = Btn((active ? "Stop " : "Start ") + (focus ? "focus" : "break"), () => _ = Load(0, action),
            focus, active ? "\uE71A" : "\uE768");
        button.Name = action.ToString();
        button.Height = 32;
        if (!focus)
        {
            button.Background = Brush("Hover");
            button.BorderBrush = Brush("Green");
        }
        actions.Add(button);
        var today = Digits(null, 13, accent);
        today.Name = kind + "Today";
        var all = Digits(null, 13, "Ink");
        all.Name = kind + "AllTime";
        totals[kind] = (today, all);
        today.Visibility = all.Visibility = Visibility.Collapsed;
        var body = Stack(heading, time, note, button, today, all);
        var card = Surface(body, 8);
        if (active) card.BorderBrush = Brush(focus ? "Accent" : "Green");
        return card;
    }

    private static Grid LogColumns(FrameworkElement kind, FrameworkElement category, FrameworkElement start, FrameworkElement stop, FrameworkElement duration)
    {
        var grid = Columns(10, kind, category, start, stop, duration);
        grid.ColumnDefinitions[0].Width = new GridLength(76);
        grid.ColumnDefinitions[2].Width = new GridLength(1.6, GridUnitType.Star);
        duration.HorizontalAlignment = HorizontalAlignment.Right;
        return grid;
    }

    private static FrameworkElement Stamp(DateTimeOffset value)
    {
        var stamp = Text(TimeOf(value), 13, "Ink", true);
        stamp.ToolTip = DayOf(value) + "  " + TimeOf(value);
        return stamp;
    }

    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel: panel.Children.Remove(element); break;
            case Decorator decorator: decorator.Child = null; break;
            case ContentControl content: content.Content = null; break;
        }
    }

    private void Render(TimerReport report)
    {
        if (reminder != null) Detach(reminder);
        Detach(history.TodayPanel);
        Detach(history.Panel);
        Detach(history.Categories);
        Children.Clear();
        actions.Clear();
        running.Clear();
        totals.Clear();
        lastDay = default;
        categoryPanel = BuildPicker(report);
        reminder ??= new(tracker, report.Reminder);
        Children.Add(categoryPanel.Space(b: 8));
        bool compact = CompactWindow(this);
        Children.Add(Columns(12, Card(TimerKind.Focus, report.Focus), Card(TimerKind.Break, report.Break)));
        Children.Add(reminder.Space(t: compact ? 4 : 8));
        Children.Add(history.TodayPanel.Space(t: compact ? 4 : 6, b: compact ? 4 : 6));
        var back = Btn("Newer", () => _ = Load(page - 1));
        var next = Btn("Older", () => _ = Load(page + 1));
        back.IsEnabled = page > 0;
        next.IsEnabled = report.More;
        var pager = Row(back, Text((page + 1).ToString(), 13, "Dim", true).Space(l: 12, r: 12), next);
        const int logSize = 1;
        int logPages = Math.Max(1, (report.Rows.Length + logSize - 1) / logSize);
        if (logPage >= logPages) logPage = logPages - 1;
        var visible = report.Rows.Skip(logPage * logSize).Take(logSize).ToArray();
        if (page == 0 && !report.More) pager.Visibility = Visibility.Collapsed;
        var headerControls = Row();
        if (logPages > 1) headerControls.Children.Add(Pager(logPage, logPages, target => { logPage = target; Render(report); }).Space(r: 10));
        headerControls.Children.Add(pager);
        var log = Stack(Pair(H("Session log"), headerControls).Space(b: 6),
            LogColumns(Label("Timer"), Label("Category"), Label("Start"), Label("Stop"), Label(CompactWindow(this) ? "Time" : "Duration")));
        if (report.Rows.Length == 0)
        {
            var empty = Text(CompactWindow(this) ? "Start a timer to see a session here." : "Your first session will appear here when you start a timer.", 14, "Dim");
            empty.TextWrapping = TextWrapping.NoWrap;
            log.Children.Add(Stack(Line(), Center(empty).Space(t: 8, b: 4)));
        }
        foreach (var entry in visible)
        {
            var accent = entry.Kind == TimerKind.Focus ? "Accent" : "Green";
            log.Children.Add(Line());
            log.Children.Add(LogColumns(Tag(entry.Kind.ToString(), accent),
                CategoryBreakdown.Caption(entry.CategoryId, CategoryName(entry.CategoryId)),
                Stamp(entry.Start.Local),
                entry.Stop.HasValue ? Stamp(entry.Stop.Value) : Text("Running", 14, accent, true),
                Digits(entry, 15, entry.Stop.HasValue ? "Ink" : accent)).Space(t: 5, b: 5));
        }
        Children.Add(Columns(12, history.Panel, Stack(history.Categories.Space(b: 8), Surface(log, 10))));
        UpdateClocks();
    }
}
