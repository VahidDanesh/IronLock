using System.Globalization;
using System.Windows.Controls;
using System.Windows.Media;
using static IronLock.App.Ui;
using static IronLock.App.TimerView;

namespace IronLock.App;

// Both Timer and Analytics use the same category colors and local dates.
internal sealed class CategoryBreakdown : StackPanel
{
    private static readonly string[] Colors = ["Accent", "#409DE6", "#E574AC", "#A776EE", "#D88244", "#599ED0", "#DD6571"];
    private static Brush Color(long id) => Brush(id == 0 ? "Muted" : Colors[(id - 1) % Colors.Length]);
    public static Border Dot(long id) => new Border
    { Width = 9, Height = 9, Background = Color(id), CornerRadius = new(5) }.Space(r: 8);

    public static DockPanel Caption(long id, string name)
    {
        var title = Text(name, 13, "Ink", true);
        title.TextWrapping = TextWrapping.NoWrap;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var panel = new DockPanel { ToolTip = name };
        panel.Children.Add(Dot(id));
        panel.Children.Add(title);
        return panel;
    }

    public static string Details(TimerDay day, CategoryHistory[] categories)
    {
        var lines = categories.Select(c => (c.Category.Name, Time: c.History.On(day.Date)))
            .Where(x => x.Time.TotalMs > 0)
            .Select(x => $"{x.Name}    {Time(x.Time.FocusMs)}  /  {Time(x.Time.BreakMs)}").ToArray();
        return ProductivityLine.Details(day) + (lines.Length == 0 ? "" : "\n\nCategory    Focus / Break\n" + string.Join("\n", lines));
    }

    internal sealed class FocusBar : FrameworkElement
    {
        private (Brush Brush, double Share)[] slices = [];
        public void Set(CategoryHistory[] categories, TimerDay day)
        {
            slices = categories.Select(c => (c.Category.Id, Ms: c.History.On(day.Date).FocusMs))
                .Where(x => x.Ms > 0).Select(x => (Color(x.Id), x.Ms / (double)day.Time.FocusMs)).ToArray();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double y = ActualHeight;
            foreach (var slice in slices)
            {
                var h = ActualHeight * slice.Share;
                y -= h;
                dc.DrawRectangle(slice.Brush, null, new Rect(0, y, ActualWidth, h));
            }
        }
    }

    private readonly int pageSize;
    private int page;
    private TimerCategory[] labels = [];
    private DateOnly lastEnd;
    private int lastLength;
    private readonly List<Action<CategoryHistory, TimerPeriod>> updateRows = [];
    private CategoryHistory[] lastData = [];
    private TimerPeriod lastPeriod = TimerHistory.Empty.Ending(DateOnly.FromDateTime(DateTime.Today), 7);

    public CategoryBreakdown(int pageSize = 0) { this.pageSize = pageSize; }

    public void Update(CategoryHistory[] data, TimerPeriod period)
    {
        lastData = data;
        lastPeriod = period;
        int length = period.Days.Length;
        var end = period.Days[^1].Date;
        if (lastLength != length || lastEnd != end || !labels.SequenceEqual(data.Select(c => c.Category)))
        {
            lastEnd = end;
            lastLength = length;
            labels = data.Select(c => c.Category).ToArray();
            page = 0;
            Rebuild();
        }
        Paint(data, period);
    }

    private void Rebuild()
    {
        Children.Clear();
        updateRows.Clear();
        Children.Add(Pair(H("By category"), Text("Select a category to see daily time", 12, "Dim")).Space(b: 8));
        Children.Add(ColumnsFor(Label("Category"), Label("Focus"), Label("Break")));
        int size = pageSize > 0 ? pageSize : Math.Max(1, labels.Length);
        int pages = Math.Max(1, (labels.Length + size - 1) / size);
        if (page >= pages) page = pages - 1;
        if (page < 0) page = 0;
        foreach (var category in labels.Skip(page * size).Take(size)) BuildRow(category, lastPeriod);
        if (pages > 1) Children.Add(Pager(page, pages, next => { page = next; Rebuild(); Paint(lastData, lastPeriod); }).Space(t: 6));
    }

    private void Paint(CategoryHistory[] data, TimerPeriod period)
    {
        int size = pageSize > 0 ? pageSize : Math.Max(1, data.Length);
        var visible = data.Skip(page * size).Take(size).ToArray();
        for (int i = 0; i < visible.Length && i < updateRows.Count; i++) updateRows[i](visible[i], period);
    }

    private static Grid ColumnsFor(FrameworkElement label, params TextBlock[] fields)
    {
        foreach (var field in fields) field.HorizontalAlignment = HorizontalAlignment.Right;
        var grid = Columns(10, [label, .. fields]);
        grid.ColumnDefinitions[0].Width = new GridLength(2.1, GridUnitType.Star);
        return grid;
    }

    private void BuildRow(TimerCategory category, TimerPeriod period)
    {
        var detail = Stack();
        detail.Visibility = Visibility.Collapsed;
        var arrow = Glyph("\uE76C", 11, "Dim");
        var caption = Caption(category.Id, category.Name);
        var text = Pair(caption, arrow.Space(l: 6));
        var open = Btn("", () =>
        {
            bool show = detail.Visibility != Visibility.Visible;
            detail.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            arrow.Text = show ? "\uE70D" : "\uE76C";
        });
        open.Name = "CategoryDetails" + category.Id;
        System.Windows.Automation.AutomationProperties.SetName(open, category.Name + " daily time");
        open.Content = text;
        open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        open.Padding = new(0, 3, 0, 3);
        open.Background = open.BorderBrush = Brushes.Transparent;
        var focus = Text("", 14, "Accent", true);
        var pause = Text("", 14, "Green", true);
        var allFocus = Text("", 14);
        var allBreak = Text("", 14);
        foreach (var value in new[] { focus, pause, allFocus, allBreak }) value.TextWrapping = TextWrapping.NoWrap;
        allFocus.Visibility = allBreak.Visibility = Visibility.Collapsed;
        focus.Name = "CategoryPeriodFocus" + category.Id;
        Children.Add(Line());
        var periodRow = ColumnsFor(open, focus, pause);
        periodRow.Children.Add(allFocus);
        periodRow.Children.Add(allBreak);
        Children.Add(periodRow.Space(t: 3, b: 3));
        Children.Add(detail);
        var daily = new List<(DateOnly Date, TextBlock Focus, TextBlock Break, ScaleTransform Scale)>();
        int dayPage = 0;
        int daySize = 3;
        void BuildDays()
        {
            detail.Children.Clear();
            daily.Clear();
            var days = period.Days.Reverse().ToArray();
            int pages = Math.Max(1, (days.Length + daySize - 1) / daySize);
            if (dayPage >= pages) dayPage = pages - 1;
            foreach (var day in days.Skip(dayPage * daySize).Take(daySize))
            {
                var f = Text("", 13, "Accent");
                var b = Text("", 13, "Green");
                f.TextWrapping = b.TextWrapping = TextWrapping.NoWrap;
                var scale = new ScaleTransform(0, 1);
                var bar = new Border { Background = Color(category.Id), RenderTransform = scale, Height = 7, CornerRadius = new(3) };
                var plot = new Border { ToolTip = "Focus relative to your busiest day in this category", Background = Brush("Line"), CornerRadius = new(3), Child = bar, Height = 7 };
                var label = Text(day.Date.ToString(CompactWindow(this) ? "MMM d" : "ddd, MMM d", CultureInfo.InvariantCulture), 13, "Dim");
                label.TextWrapping = TextWrapping.NoWrap;
                detail.Children.Add(ColumnsFor(label, f, b).Space(t: 4, b: 2));
                detail.Children.Add(plot.Space(b: 4));
                daily.Add((day.Date, f, b, scale));
            }
            if (pages > 1) detail.Children.Add(Pager(dayPage, pages, next => { dayPage = next; BuildDays(); DrawDays(); }).Space(t: 4));
        }
        CategoryHistory? last = null;
        void DrawDays()
        {
            if (last == null || detail.Visibility != Visibility.Visible) return;
            if (daily.Count == 0) BuildDays();
            var peak = Math.Max(1, daily.Max(d => last.History.On(d.Date).FocusMs));
            foreach (var day in daily)
            {
                var sum = last.History.On(day.Date);
                day.Focus.Text = Time(sum.FocusMs);
                day.Break.Text = Time(sum.BreakMs);
                day.Scale.ScaleX = sum.FocusMs / (double)peak;
            }
        }
        open.Click += (_, _) => DrawDays();
        updateRows.Add((item, current) =>
        {
            if (last?.History == item.History) return;
            last = item;
            var sum = default(TimerTotals);
            foreach (var day in current.Days) sum += item.History.On(day.Date);
            focus.Text = Time(sum.FocusMs);
            pause.Text = Time(sum.BreakMs);
            allFocus.Text = Time(item.History.AllTime.FocusMs);
            allBreak.Text = Time(item.History.AllTime.BreakMs);
            periodRow.ToolTip = "All time  " + allFocus.Text + " focus  /  " + allBreak.Text + " break";
            DrawDays();
        });
    }
}
