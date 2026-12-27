using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using static IronLock.App.Ui;

namespace IronLock.App;

// Schedule, daily cap, analytics, and settings pages.
public partial class MainWindow
{
    private static string Day(int i) => new[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }[i];
    private static string FormatMinute(int m) => ClockLabel(m);
    private BlockProfile Profile(Guid id) => state.Profiles.First(p => p.Id == id);

    private void AddSchedule(int? day = null)
    {
        if (Selected.Empty) { Toast("Add apps or websites to this profile first."); return; }
        int mask = day is int d ? 1 << d : 62;
        StartDialog(Selected, new(Guid.NewGuid(), Selected.Id, mask, 540, 780, new()));
    }

    // Daily cap chips and the Minutes per day field both end here.
    private void ApplyTypedCap(BlockProfile profile, TextBox amount)
    {
        if (int.TryParse(LockDuration.NormalizeDigits(amount.Text), out int minutes)) _ = SetCap(profile, minutes);
        else Toast("Enter a number of minutes.");
    }

    private async Task SetCap(BlockProfile profile, int minutes)
    {
        if (profile.Empty) { Toast("Add apps or websites to this profile first."); return; }
        if (minutes is < 1 or > 1440) { Toast("Choose 1 to 1,440 minutes."); return; }
        var existing = state.Budgets.Find(b => b.ProfileId == profile.Id);
        var budget = new AllowanceBudget(existing?.Id ?? Guid.NewGuid(), profile.Id, minutes);
        await Send(new(Op.SaveBudget, Budget: budget), () => Toast(existing == null
            ? profile.Name + " is capped at " + minutes + " minutes a day"
            : profile.Name + " daily cap is now " + minutes + " minutes"));
    }

    private static Border Tap(Border box, Action click)
    {
        box.Cursor = Cursors.Hand;
        box.MouseLeftButtonUp += (_, e) => { click(); e.Handled = true; };
        return box;
    }

    internal static string CapLeft(int seconds)
    {
        seconds = Math.Max(0, seconds);
        if (seconds >= 3600) return $"{seconds / 3600}h {seconds / 60 % 60}m left";
        if (seconds >= 60) return $"{seconds / 60} min left";
        return seconds + "s left";
    }

    internal static string CapUsed(int used, int minutes)
    {
        used = Math.Max(0, used);
        if (used <= 0) return "0 of " + minutes + " minutes used today";
        if (used < 60) return "Less than a minute used today";
        return used / 60 + " of " + minutes + " minutes used today";
    }

    private FrameworkElement CapCard(AllowanceBudget budget)
    {
        var profile = Profile(budget.ProfileId);
        int left = Math.Max(0, budget.Minutes * 60 - budget.Used);
        times[budget.Id] = Text(CapLeft(left), 22, "Ink", true);
        budgetMeters[budget.Id] = new BudgetMeter();
        budgetMeters[budget.Id].Update(budget.Used, budget.Minutes);
        budgetUsed[budget.Id] = Text(CapUsed(budget.Used, budget.Minutes), 13, "Dim");
        var amount = Field(budget.Minutes.ToString(), 4);
        amount.Width = 140;
        amount.Name = "DailyCapMinutes";
        var chips = Wrap(new[] { 15, 30, 45, 60, 90 }.Select(m => Btn(m + " min", () => _ = SetCap(profile, m), budget.Minutes == m).Space(r: 6, b: 8)).ToArray());
        var drivers = Text("", 12, "Dim");
        drivers.Visibility = Visibility.Collapsed;
        _ = LoadCapDrivers(profile, drivers);
        var body = Stack(
            Pair(Stack(Text(profile.Name, 14, "Ink", true), Text(budget.Minutes + " minutes a day", 13, "Dim").Space(t: 2)),
                Link("Remove", () =>
                {
                    if (Confirm("Remove daily cap?", profile.Name + " will no longer lock at a daily limit.", "Remove"))
                        _ = Send(new(Op.RemoveBudget, budget.Id));
                })),
            times[budget.Id].Space(t: 8, b: 6),
            budgetMeters[budget.Id].Space(b: 6),
            budgetUsed[budget.Id].Space(b: 4),
            drivers.Space(b: 8),
            chips,
            Text("Or type a different number of minutes", 13, "Dim").Space(b: 6),
            Row(Hint(amount, "Minutes per day").Space(r: 10), Btn("Change cap", () => ApplyTypedCap(profile, amount))));
        return body;
    }

    private async Task LoadCapDrivers(BlockProfile profile, TextBlock target)
    {
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var report = await activity.Read(db => db.Usage(today, today));
            if (!report.Enabled)
            {
                target.Text = "Turn on Usage recording to see top apps/sites.";
                target.Visibility = Visibility.Visible;
                return;
            }
            var matching = report.Apps.Where(a => profile.Apps.Any(r => r.Name.Equals(a.Name, StringComparison.OrdinalIgnoreCase)))
                .Concat(report.Sites.Where(s => profile.Blocks(s.Name)))
                .OrderByDescending(x => x.Milliseconds)
                .ToArray();
            if (matching.Length == 0)
            {
                target.Text = "No matching app or site usage recorded today.";
                target.Visibility = Visibility.Visible;
                return;
            }
            static string Label(UsageRow row)
            {
                string name = row.Kind == UsageKind.Application ? ForegroundTarget.AppName(row.Name) : row.Name;
                string dur = row.Milliseconds is > 0 and < 1000 ? "<1s" : TimerView.Time(row.Milliseconds);
                return $"{name} {dur}";
            }
            target.Text = "Top today: " + string.Join(" · ", matching.Take(3).Select(Label));
            target.ToolTip = string.Join("\n", matching.Take(10).Select(Label));
            target.Visibility = Visibility.Visible;
        }
        catch (Exception) { }
    }

    private FrameworkElement Schedule()
    {
        HeaderAction.Content = ProfilePicker();
        bool socialOn = BuiltInPresets.Social.Any(x => x.Selected(Selected));
        var social = state.Profiles.Find(p => p.Name == "Social apps");
        var heading = Pair(H("Weekly focus hours"), Btn("+ Add schedule", () => AddSchedule(), true));
        var week = Stack(heading.Space(b: 6),
            Text("Click a day to add hours. Click a time block to edit it.", 13, "Dim").Space(b: 8));
        var cells = Enumerable.Range(0, 7).Select(d =>
        {
            var today = (int)DateTime.Today.DayOfWeek == d;
            var column = Stack(Center(Text(Day(d), 13, today ? "Accent" : "Dim", true)).Space(b: 6));
            var rules = state.Schedules.Where(r => (r.Days & (1 << d)) != 0).OrderBy(r => r.Start).ToArray();
            foreach (var rule in rules)
            {
                var block = Surface(Center(Stack(Text(FormatMinute(rule.Start), 13, "Accent", true),
                    Text(FormatMinute(rule.End), 13, "Dim"))), 7, "Selected", 9).Space(b: 6);
                block.ToolTip = "Edit " + Profile(rule.ProfileId).Name;
                column.Children.Add(Tap(block, () => StartDialog(Profile(rule.ProfileId), rule)));
            }
            if (rules.Length == 0) column.Children.Add(Center(Text("Add", 13, "Muted")));
            var cell = Surface(column, 7, "Input", 11);
            if (today) cell.BorderBrush = Brush("Accent");
            cell.ToolTip = "Add hours on " + Day(d);
            return Tap(cell, () => AddSchedule(d));
        }).ToArray();
        week.Children.Add(Columns(6, cells).Space(b: 8));
        foreach (var r in state.Schedules)
        {
            week.Children.Add(Line());
            string days = string.Join(", ", Enumerable.Range(0, 7).Where(i => (r.Days & (1 << i)) != 0).Select(Day));
            var row = Pair(Stack(Text(Profile(r.ProfileId).Name + ", " + TierName(r.Options.Tier), 14, "Ink", true),
                Text($"{days}   {FormatMinute(r.Start)} – {FormatMinute(r.End)}", 13, "Dim").Space(t: 2)),
                Row(Link("Edit", () => StartDialog(Profile(r.ProfileId), r)), Link("Remove", () =>
                {
                    if (Confirm("Remove schedule?", Profile(r.ProfileId).Name + " will no longer lock on this timetable.", "Remove"))
                        _ = Send(new(Op.RemoveSchedule, r.Id));
                })));
            week.Children.Add(Tap(new Border { Child = row, Background = Brushes.Transparent, Padding = new(0, 6, 0, 6) },
                () => StartDialog(Profile(r.ProfileId), r)));
        }
        if (state.Schedules.Count == 0) week.Children.Add(Text(Selected.Empty
            ? "Add apps or websites to this profile first, then add a weekly time block."
            : "No weekly hours yet. Click a day, or add a schedule, to lock this profile automatically.", 13, "Dim"));

        var selectedCap = state.Budgets.Find(b => b.ProfileId == Selected.Id);
        var amount = Field("", 4);
        amount.Width = 140;
        amount.Name = "DailyCapMinutes";
        var budgets = Stack(H("Daily cap"),
            Text("Counts time while apps or sites from " + Selected.Name + " are in front. At the limit, this profile locks until midnight.", 13, "Dim").Space(t: 4, b: 6),
            Text(socialOn
                ? "Social apps that are on in this profile count toward the cap."
                : "Turn social presets on in this profile if those apps should count toward the cap.", 13, "Dim").Space(b: 8));
        if (Selected.Empty)
            budgets.Children.Add(Text("Add apps or websites to this profile first, then set a daily cap.", 13, "Dim"));
        else if (selectedCap != null)
            budgets.Children.Add(CapCard(selectedCap));
        else
        {
            budgets.Children.Add(Text("Choose a daily limit for " + Selected.Name + ".", 13, "Dim").Space(b: 6));
            budgets.Children.Add(Wrap(new[] { 15, 30, 45, 60, 90 }.Select(m => Btn(m + " min", () => _ = SetCap(Selected, m), m == 30).Space(r: 6, b: 6)).ToArray()));
            budgets.Children.Add(Text("Or type a different number of minutes", 13, "Dim").Space(t: 4, b: 6));
            budgets.Children.Add(Row(Hint(amount, "Minutes per day").Space(r: 10), Btn("Set daily cap", () => ApplyTypedCap(Selected, amount), true)));
        }

        var others = state.Budgets.Where(b => b.ProfileId != Selected.Id).ToArray();
        var side = Stack();
        if (others.Length > 0)
        {
            side.Children.Add(H("Other profiles").Space(b: 8));
            foreach (var b in others) side.Children.Add(Surface(CapCard(b), 10, "Input", 10).Space(b: 8));
        }

        FrameworkElement? socialCard = null;
        if (!socialOn && social != null && social.Id != Selected.Id)
        {
            var socialCap = state.Budgets.Find(b => b.ProfileId == social.Id);
            var socialBody = Stack(H("Social apps"),
                Text("This profile does not include the social presets. Cap the Social apps profile, or turn those presets on here.", 13, "Dim").Space(t: 4, b: 8));
            if (socialCap != null) socialBody.Children.Add(Surface(CapCard(socialCap), 10, "Input", 10));
            else socialBody.Children.Add(Wrap(
                Btn("Open Social apps", () => { current = social.Id; draft = null; Draw(); }, true).Space(r: 6, b: 6),
                Btn("Edit profile", () => Navigate(1)).Space(b: 6)));
            socialCard = Surface(socialBody);
        }
        else if (!socialOn)
        {
            socialCard = Surface(Stack(H("Social apps"),
                Text("Turn social presets on in this profile, then set a daily cap.", 13, "Dim").Space(t: 4, b: 8),
                Btn("Edit profile", () => Navigate(1), true)));
        }
        if (socialCard != null) side.Children.Add(socialCard);

        return side.Children.Count == 0
            ? Stack(Surface(week), Surface(budgets).Space(t: 10))
            : Stack(Surface(week).Space(b: 10), Columns(12, Surface(budgets), Surface(side)));
    }

    private FrameworkElement Analytics()
    {
        var time = Text("", 22, "Ink", true);
        var attempts = Text("", 22, "Ink", true);
        var streak = Text("", 22, "Ink", true);
        var values = Columns(12, Metric("\uE916", "Lock time", time, "Accent"),
            Metric("\uEA18", "Blocked attempts", attempts, "Green"),
            Metric("\uE945", "Current streak", streak, "Amber"));
        var rate = Text("—", 14, "Amber", true);
        rate.Name = "AnalyticsRate";
        var badge = Row(Tag("Lock time").Space(r: 8), Tag("Attempts", "Green").Space(r: 12),
            Text("7-day productivity", 13, "Dim"), rate.Space(l: 6));
        var chart = Stack(Pair(H("This week"), badge).Space(b: 8));
        static Rectangle Bar(string color) => new()
        {
            Width = 15,
            RadiusX = 4,
            RadiusY = 4,
            Fill = Brush(color),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        var columns = Enumerable.Range(0, 7).Select(_ => new
        {
            Detail = Text("", 12, "Dim"),
            Locked = Bar("Primary"),
            Attempts = Bar("Green"),
            Day = Text("", 13, "Dim", true),
            Rate = Text("—", 13, "Amber", true)
        }).ToArray();
        var plot = new Grid { Height = CompactLayout ? 56 : 84 };
        var groups = columns.Select(c =>
        {
            var group = new Grid { Background = Brushes.Transparent };
            group.Children.Add(Center(Row(c.Locked.Space(r: 5), c.Attempts)));
            return group;
        }).ToArray();
        var trend = new ProductivityLine();
        plot.Children.Add(Columns(0, groups));
        plot.Children.Add(trend);
        chart.Children.Add(Columns(0, columns.Select(c => Center(c.Detail)).ToArray()).Space(b: 6));
        chart.Children.Add(plot);
        chart.Children.Add(Line().Space(b: 7));
        chart.Children.Add(Columns(0, columns.Select(c => Stack(Center(c.Day), Center(c.Rate).Space(t: 3))).ToArray()));
        TimerReport? timers = null;
        var byCategory = new CategoryBreakdown(5);
        var topics = Surface(byCategory);
        topics.Visibility = Visibility.Collapsed;
        var passes = Text("", 13, "Dim").Space(t: 4, b: 8);
        var split = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var chartCard = Surface(chart);
        bool? placedTopics = null;
        void PlaceCharts()
        {
            bool show = topics.Visibility == Visibility.Visible;
            if (placedTopics == show) return;
            split.Content = null;
            if (chartCard.Parent is Panel chartParent) chartParent.Children.Remove(chartCard);
            if (topics.Parent is Panel topicParent) topicParent.Children.Remove(topics);
            split.Content = show ? Columns(12, chartCard, topics) : chartCard;
            placedTopics = show;
        }
        void Update()
        {
            var now = activity.Now;
            var today = DateOnly.FromDateTime(now.Local.Date);
            var period = (timers?.HistoryAt(now) ?? TimerHistory.Empty)
                .Ending(today, 7, timers == null ? null : activity.LockTimes);
            var categories = timers?.CategoriesAt(now) ?? [];
            if (timers != null)
            {
                byCategory.Update(categories, period);
                topics.Visibility = Visibility.Visible;
            }
            PlaceCharts();
            var stats = period.Days.Select(d => state.Stats.GetValueOrDefault(d.Date) ?? new()).ToArray();
            time.Text = ShortTime(stats.Sum(x => x.Seconds));
            attempts.Text = stats.Sum(x => x.Attempts).ToString();
            streak.Text = dashboard.Streak;
            passes.Text = $"{stats.Sum(x => x.Passes)} passes this week   ·   {ShortTime(stats.Sum(x => x.PassSeconds))} used   ·   {ShortTime(stats.Sum(x => x.Saved))} unused";
            rate.Text = ProductivityLine.Rate(period.ProductivityRate);
            badge.ToolTip = ProductivityLine.Summary(period);
            trend.Update(period);
            var maxSeconds = Math.Max(1, stats.Max(x => x.Seconds));
            var maxAttempts = Math.Max(1, stats.Max(x => x.Attempts));
            for (int i = 0; i < columns.Length; i++)
            {
                var day = period.Days[i];
                var c = columns[i];
                c.Detail.Text = CompactLayout ? $"{ShortTime(stats[i].Seconds)}\n{stats[i].Attempts}" : $"{ShortTime(stats[i].Seconds)}\n{stats[i].Attempts} blocked";
                c.Detail.TextAlignment = TextAlignment.Center;
                c.Detail.TextWrapping = CompactLayout ? TextWrapping.NoWrap : TextWrapping.Wrap;
                c.Detail.ToolTip = $"{ShortTime(stats[i].Seconds)}, {stats[i].Attempts} blocked";
                c.Locked.Height = plot.Height * stats[i].Seconds / maxSeconds;
                c.Attempts.Height = plot.Height * stats[i].Attempts / maxAttempts;
                c.Day.Text = day.Date == today ? "Today" : Day((int)day.Date.DayOfWeek);
                c.Rate.Text = day.ProductivityRate.HasValue ? ProductivityLine.Percent(day.ProductivityRate) : "";
                groups[i].ToolTip = c.Rate.ToolTip = timers == null ? "Timer history unavailable" : CategoryBreakdown.Details(day, categories);
            }
        }
        var pulse = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        pulse.Tick += (_, _) => { if (chart.IsVisible) Update(); };
        chart.Loaded += async (_, _) =>
        {
            pulse.Start();
            try { timers = await activity.Read(db => db.Timers()); }
            catch (Exception) { timers = null; }
            if (chart.IsLoaded) Update();
        };
        chart.Unloaded += (_, _) => pulse.Stop();
        Update();
        var history = Stack(H("Session history"), passes);
        if (state.History.Count == 0) history.Children.Add(Text("Completed locks and allowance notes will appear here.", 14, "Dim"));
        else
        {
            var historyRows = Stack();
            foreach (var log in state.History)
                historyRows.Children.Add(Stack(Line(), Pair(Text(log.Description), Text(log.When.ToString("MMM d   h:mm tt", System.Globalization.CultureInfo.InvariantCulture), 12, "Dim").Space(l: 15)).Space(t: 6, b: 6)));
            history.Children.Add(InnerScroll(historyRows, CompactLayout ? 170 : 250));
        }
        PlaceCharts();
        return Stack(values.Space(b: 10), split.Space(b: 10), Surface(history));
    }

    private FrameworkElement Settings()
    {
        var themes = new Dictionary<string, Button>();
        foreach (var (id, label) in new[] { ("classic", "Classic"), ("classic-light", "Classic light"), ("dark", "Dark"), ("light", "Light"), ("ocean", "Ocean"), ("custom", "Custom") })
        {
            var b = Btn(label, () => { App.Theme(id, !test); Draw(); });
            bool on = App.ThemeName == id;
            b.Background = Brush(on ? "Selected" : "Hover");
            b.Foreground = Brush(on ? "Ink" : "Dim");
            b.BorderBrush = Brush(on ? "Accent" : "Line");
            themes[id] = b;
        }
        var custom = Stack();
        if (App.ThemeName == "custom")
        {
            var darkBase = Btn("Dark base", () => { App.Custom("dark", App.CustomAccent, !test); Draw(); });
            var lightBase = Btn("Light base", () => { App.Custom("light", App.CustomAccent, !test); Draw(); });
            bool light = App.CustomBase == "light";
            darkBase.Background = Brush(light ? "Hover" : "Selected");
            lightBase.Background = Brush(light ? "Selected" : "Hover");
            darkBase.BorderBrush = Brush(light ? "Line" : "Accent");
            lightBase.BorderBrush = Brush(light ? "Accent" : "Line");
            var hex = Field(App.CustomAccent, 7);
            hex.Name = "CustomAccent";
            var apply = Btn("Use color", () =>
            {
                if (App.NormalizeAccent(hex.Text) is not string next) { Toast("Use a color such as #5EB1C4."); return; }
                App.Custom(App.CustomBase, next, !test); Draw();
            });
            var pick = Btn("Pick a color", () =>
            {
                var current = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(App.CustomAccent)!;
                using var dialog = new System.Windows.Forms.ColorDialog
                {
                    FullOpen = true,
                    Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B)
                };
                if (dialog.ShowDialog(new ThemeOwner(this)) != System.Windows.Forms.DialogResult.OK) return;
                App.Custom(App.CustomBase, $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}", !test);
                Draw();
            });
            var swatches = Wrap(new[] { "#5EB1C4", "#3D8BFF", "#8B7CFF", "#3CB371", "#E0B15A", "#E57373", "#EDEDED", "#171717" }.Select(color =>
            {
                var chip = Btn("", () => { App.Custom(App.CustomBase, color, !test); Draw(); });
                chip.Width = 34; chip.Height = 28; chip.Padding = new(0);
                chip.Background = Brush(color);
                chip.BorderBrush = Brush(string.Equals(App.CustomAccent, color, StringComparison.OrdinalIgnoreCase) ? "Ink" : "Line");
                chip.ToolTip = color;
                return (UIElement)chip.Space(r: 6, b: 6);
            }).ToArray());
            custom.Children.Add(Text("Custom uses Classic surfaces. Pick a base, then an accent.", 13, "Dim").Space(t: 8, b: 8));
            custom.Children.Add(Columns(8, darkBase, lightBase).Space(b: 8));
            custom.Children.Add(swatches);
            custom.Children.Add(Columns(8, hex, apply, pick).Space(t: 4));
        }
        var usage = Toggle("Off", false);
        usage.Name = "UsageOptIn";
        void ShowUsage(bool on) { usage.IsChecked = on; usage.Content = on ? "On" : "Off"; }
        _ = activity.Read(db => db.Enabled).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) Dispatcher.BeginInvoke(() => ShowUsage(t.Result));
        });
        usage.Click += async (_, _) =>
        {
            bool on = usage.IsChecked == true;
            ShowUsage(on);
            try { await activity.Read(db => { db.SetEnabled(on); return true; }); Toast(on ? "Usage recording is on. Totals stay on this computer." : "Usage recording is off."); }
            catch (Exception) { Toast("Could not update usage recording."); ShowUsage(!on); }
        };
        var updateText = Text(string.IsNullOrEmpty(updateStatus)
            ? "IronLock " + AppUpdate.Current + " is installed. Check GitHub only when you ask."
            : updateStatus, 13, "Dim");
        var update = Btn(pendingUpdate?.Newer == true ? "Update IronLock" : "Check for updates", null, true);
        update.Click += async (_, _) =>
        {
            if (pendingUpdate?.Newer == true) await InstallUpdate(updateText, update);
            else await CheckForUpdates(updateText, update);
        };
        return Columns(12,
            Stack(
                Surface(Stack(H("Appearance").Space(b: 8),
                    Text("Classic is black and white. Dark, Light, and Ocean use teal. Custom lets you pick a base and accent.", 13, "Dim").Space(b: 8),
                    Columns(8, themes["classic"], themes["classic-light"], themes["dark"]).Space(b: 6),
                    Columns(8, themes["light"], themes["ocean"], themes["custom"]),
                    custom)),
                Surface(Stack(H("Usage").Space(b: 8),
                    Text("Optional. When on, IronLock stores only app names and website domains on this computer. Nothing is uploaded.", 13, "Dim").Space(b: 8),
                    usage)).Space(t: 10),
                Surface(Stack(H("Updates").Space(b: 8),
                    Text(client.UserMode
                        ? "Updates download from GitHub only after you click. The installer hash is checked first. This-account installs do not need administrator approval."
                        : "Updates download from GitHub only after you click. The installer hash is checked first. Windows still asks for administrator approval.", 13, "Dim").Space(b: 8),
                    updateText.Space(b: 8), update)).Space(t: 10)),
            Stack(
                Surface(Stack(H("Protection").Space(b: 8), Text(client.Local ?
                "Simulation runs in memory. Closing the tray clears it. Apps, tabs, policies and hosts stay untouched." :
                client.UserMode ?
                "This account install closes matching apps and blocked browser tabs while IronLock is running. It does not change the hosts file or machine browser policies." :
                "The Windows service manages timers, browser policies, hosts entries and matching apps. Website changes can affect every user on this PC.",
                13, "Dim"), Text("Keep the tray running for tab checks and daily limits. Save work before starting a lock.", 13, "Dim").Space(t: 8),
                Text(client.UserMode
                    ? "Closing the tray ends this-account protection. Hard lock cannot be cancelled. Freeze lasts 24 hours and allows one 5-minute break a week."
                    : "Hard lock cannot be cancelled. Freeze lasts 24 hours and allows one 5-minute break a week. An administrator can uninstall IronLock to restore access.", 13, "Dim").Space(t: 8))),
                Surface(Stack(H("Privacy").Space(b: 8),
                    Text("IronLock does not collect, upload or sell information from this computer. It has no account or telemetry. The only network use is an update check you start in Settings.", 13, "Dim"),
                    Text("The timer stores only the Focus and Break sessions you start. Usage history is optional and local. Daily limits look at the current foreground window while a limit is active.", 13, "Dim").Space(t: 8),
                    VersionFooter().Space(t: 12))).Space(t: 10)));
    }

    private static FrameworkElement VersionFooter()
    {
        string appVersion = AppUpdate.Current;
        string? serviceVersion = null;
        try
        {
            string servicePath = System.IO.Path.Combine(AppContext.BaseDirectory, "IronLock.Service.exe");
            if (File.Exists(servicePath))
            {
                string raw = System.Diagnostics.FileVersionInfo.GetVersionInfo(servicePath).ProductVersion ?? "";
                serviceVersion = raw.Split('+', 2)[0];
            }
        }
        catch (Exception) { }
        bool mismatch = !string.IsNullOrEmpty(serviceVersion) && serviceVersion != appVersion;
        string label = string.IsNullOrEmpty(serviceVersion)
            ? $"IronLock for Windows, version {appVersion}"
            : mismatch
                ? $"IronLock App {appVersion} · Service {serviceVersion} (version mismatch — update or reinstall)"
                : $"IronLock for Windows, version {appVersion} (App & Service)";
        return Text(label, 13, mismatch ? "Amber" : "Accent", true);
    }
}

internal sealed class BudgetMeter : Grid
{
    private readonly Border fill;
    private int used, total = 1;

    public BudgetMeter()
    {
        Height = 12;
        Children.Add(new Border { Background = Brush("Line"), CornerRadius = new(6), Height = 12 });
        fill = new Border { Background = Brush("Accent"), CornerRadius = new(6), Height = 12, HorizontalAlignment = HorizontalAlignment.Left };
        Children.Add(fill);
        SizeChanged += (_, _) => Paint();
    }

    public void Update(int usedSeconds, int minutes)
    {
        used = Math.Max(0, usedSeconds);
        total = Math.Max(1, minutes * 60);
        Paint();
    }

    private void Paint()
    {
        double remain = Math.Clamp(1 - used / (double)total, 0, 1);
        fill.Width = ActualWidth * remain;
        fill.Background = Brush(remain <= 0.1 ? "Red" : remain <= 0.25 ? "Amber" : "Accent");
    }
}

file sealed class ThemeOwner : System.Windows.Forms.IWin32Window
{
    public ThemeOwner(Window window) => Handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
    public IntPtr Handle { get; }
}
