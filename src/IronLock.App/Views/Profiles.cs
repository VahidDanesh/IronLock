using System.Windows.Controls;
using Microsoft.Win32;
using static IronLock.App.Ui;

namespace IronLock.App;

// Profiles page: name, presets, apps, and websites.
public partial class MainWindow
{
    private static async Task<BlockProfile> PresetChange(BlockProfile p, Preset preset, bool add)
    {
        if (!add) return p with
        {
            Apps = p.Apps.Where(a => !preset.Apps.Any(b => a.Key == b.Key)).ToArray(),
            Sites = p.Sites.Except(preset.Sites).ToArray()
        };
        AppRule[] apps = await Task.Run(() => InstalledAppScanner.EnrichAll(preset.Apps));
        return p.Add(apps, preset.Sites);
    }

    private FrameworkElement Profiles()
    {
        var s = draft != null && draft.Id != Selected.Id ? null : Active;
        bool locked = s != null;
        var p = s?.Profile ?? draft ?? Selected;
        HeaderAction.Content = Row(ProfilePicker().Space(r: 10), Btn("+ New", () =>
        {
            if (!ConfirmDiscard()) return;
            draft = new() { Name = "New profile" }; section = 0; Draw();
        }));
        var input = Field(p.Name, 64);
        input.IsReadOnly = locked;
        var body = Stack();
        var actions = Row();
        if (locked)
        {
            actions.Children.Add(Tag("Locked · Add only", "Amber"));
            body.Children.Add(Pair(input.Space(r: 14), actions).Space(b: 8));
        }
        else
        {
            if (p.Id == Selected.Id) actions.Children.Add(Link("Delete", () =>
            {
                if (Confirm("Delete profile?", p.Name + " will be removed from this computer.", "Delete"))
                    _ = Send(new(Op.RemoveProfile, p.Id), () => { draft = null; current = Guid.Empty; });
            }).Space(r: 10));
            var save = Btn("Save profile", () => _ = Send(new(Op.SaveProfile, Profile: draft ?? p),
                () => { current = p.Id; draft = null; Toast("Profile saved"); }), true);
            save.IsEnabled = HasUnsaved;
            actions.Children.Add(save);
            body.Children.Add(Pair(input.Space(r: 14), actions).Space(b: 8));
            var unsaved = Pair(Text("Unsaved changes. Save this profile to keep them.", 13, "Amber"),
                Link("Discard", () => { draft = null; Draw(); })).Space(b: 8);
            unsaved.Visibility = HasUnsaved ? Visibility.Visible : Visibility.Collapsed;
            body.Children.Add(unsaved);
            input.TextChanged += (_, _) =>
            {
                draft = (draft ?? p) with { Name = input.Text };
                unsaved.Visibility = HasUnsaved ? Visibility.Visible : Visibility.Collapsed;
                save.IsEnabled = HasUnsaved;
            };
        }
        body.Children.Add(Text("Click a preset to turn it on or off.", 13, "Dim").Space(b: 6));
        var presets = Wrap();
        var order = PresetOrder.Load();
        int visible = morePresets ? order.Length : Math.Min(5, order.Length);
        for (int i = 0; i < visible; i++)
        {
            var x = order[i];
            var on = x.Selected(p);
            var chip = Btn("", async () =>
            {
                var changed = await PresetChange(draft ?? p, x, !on);
                if (s != null) await Send(new(Op.Add, s.Id, new() { Sites = x.Sites, Apps = changed.Apps.Where(a => x.Apps.Any(z => z.Key == a.Key)).ToArray() }));
                else if (HasUnsaved) { draft = changed; Draw(); }
                else await Send(new(Op.SaveProfile, Profile: changed), () => { draft = null; Toast(on ? x.Name + " is off" : x.Name + " is on"); });
            }).Space(r: 6, b: morePresets ? 4 : 8);
            chip.Content = Row(Logo(PresetOrder.LogoIndex(x)).Space(r: 8), Text(x.Name + (x.Name == "YouTube Shorts" ? " only" : ""), 13, "Ink", true).Space(r: 8), Text(on ? "On" : "Off", 12, on ? "Ink" : "Dim", true));
            chip.Padding = new(8, 4, 10, 4);
            chip.ToolTip = on ? x.Name + " is on" : "Turn on " + x.Name;
            if (on) { chip.Background = Brush("Selected"); chip.BorderBrush = Brush("Accent"); chip.Foreground = Brush("Accent"); }
            chip.IsEnabled = !locked || !on;
            presets.Children.Add(chip);
        }
        body.Children.Add(presets.Space(b: morePresets ? 0 : 4));
        if (order.Length > 5)
            body.Children.Add(Btn(morePresets ? "Hide extra presets" : $"More presets ({order.Length - 5})", () => { morePresets = !morePresets; Draw(); }).Space(b: morePresets ? 4 : 8));
        string[] labels = [$"Desktop apps, {p.Apps.Length}", $"Websites, {p.Sites.Length}", $"Exceptions, {p.Exceptions.Length}"];
        body.Children.Add(Columns(8, labels.Select((label, i) =>
        {
            var b = Btn(label, () => { section = i; profileSearch = ""; Draw(); }, i == section);
            return b;
        }).ToArray()).Space(b: 10));
        var panel = Stack();
        var entries = new List<(string SearchText, FrameworkElement Row)>();
        if (section == 0)
        {
            panel.Children.Add(Wrap(Btn("+ Running apps", () => Pick(false)).Space(r: 8), Btn("Installed & Store apps", () => Pick(true)).Space(r: 8),
                Btn("Browse .exe", () =>
                {
                    var d = new OpenFileDialog { Filter = "Windows application (*.exe)|*.exe", CheckFileExists = true };
                    if (d.ShowDialog(this) == true) _ = AddApp(d.FileName);
                })).Space(b: 8));
            if (p.Apps.Length == 0) panel.Children.Add(Text("No desktop apps selected. Add a running app, an installed app, or browse to an .exe.", 14, "Dim").Space(t: 10));
            else InstalledAppScanner.EnsurePathCache(() => Dispatcher.BeginInvoke(() => { if (page == 1 && section == 0) Draw(); }));
            foreach (var a in p.Apps)
            {
                var badge = InstalledAppScanner.IconFor(a.Path ?? InstalledAppScanner.CachedPath(a.Name));
                int logo = badge == null ? PresetOrder.LogoIndexFor(a.Name) : -1;
                FrameworkElement icon = badge != null
                    ? new Image { Source = badge, Width = 20, Height = 20 }
                    : logo >= 0 ? Logo(logo, 20)
                    : Glyph("\uECAA", 18, "Accent");
                var text = Text(a.Path ?? "All matching installations", 12, "Dim").Space(t: 1);
                text.TextTrimming = TextTrimming.CharacterEllipsis; text.TextWrapping = TextWrapping.NoWrap; text.ToolTip = a.Path;
                var detail = Pair(Stack(Text(a.Name, 14, "Ink", true), text), Tag(a.Hash != null ? "This file" : "Any copy"));
                var line = new DockPanel();
                line.Children.Add(icon.Space(r: 10)); line.Children.Add(detail);
                entries.Add((a.Name + " " + (a.Path ?? ""), RuleRow(line, locked, () => { draft = (draft ?? p) with { Apps = p.Apps.Except([a]).ToArray() }; Draw(); }, morePresets)));
            }
        }
        else
        {
            bool exceptions = section == 2;
            if (exceptions)
            {
                var study = Toggle("Strict study mode: allow only these sites", p.Study).Space(b: 8);
                study.IsEnabled = !locked;
                study.Click += (_, _) => { draft = (draft ?? p) with { Study = study.IsChecked == true }; Draw(); };
                panel.Children.Add(study);
                panel.Children.Add(Text(p.Study ? "All other websites will be blocked." : "Allow paths inside a blocked domain, such as reddit.com/r/matlab.", 13, "Dim").Space(b: 8));
            }
            if (!locked || !exceptions)
            {
                var field = Field("", 512);
                var suggest = Link("", () => { }); suggest.Visibility = Visibility.Collapsed;
                field.ToolTip = exceptions ? "Example: reddit.com/r/matlab" : "Example: youtube.com/shorts";
                async void Add(string raw)
                {
                    try
                    {
                        var normalized = DomainNormalizer.Normalize(raw);
                        if (s != null) { await Send(new(Op.Add, s.Id, new() { Sites = [normalized] })); return; }
                        var updated = draft ?? p;
                        draft = exceptions ? updated with { Exceptions = updated.Exceptions.Append(normalized).Distinct().ToArray() } :
                            updated.Add([], [normalized]);
                        Draw();
                    }
                    catch (Exception ex) { Toast(ex.Message); }
                }
                field.TextChanged += (_, _) =>
                {
                    var other = DomainNormalizer.Suggest(field.Text);
                    var existing = exceptions ? p.Exceptions : p.Sites;
                    suggest.Content = "+ " + other;
                    suggest.Visibility = other == null || existing.Contains(other) ? Visibility.Collapsed : Visibility.Visible;
                };
                field.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Add(field.Text); };
                suggest.Click += (_, _) => Add(DomainNormalizer.Suggest(field.Text)!);
                panel.Children.Add(Pair(Hint(field, exceptions ? "reddit.com/r/matlab" : "youtube.com").Space(r: 10), Btn(exceptions ? "+ Add exception" : "+ Add website", () => Add(field.Text), true)).Space(b: 6));
                panel.Children.Add(suggest);
            }
            var urls = exceptions ? p.Exceptions : p.Sites;
            if (urls.Length == 0) panel.Children.Add(Text(exceptions
                ? "No exceptions yet. Add a path such as reddit.com/r/matlab if you need one site to stay open."
                : "No websites selected. Add a domain such as youtube.com.", 14, "Dim").Space(t: 10));
            foreach (string url in urls)
            {
                var tag = Tag(url.Contains('/') ? "Path only" : "Full domain", url.Contains('/') ? "Green" : "Accent");
                int logo = PresetOrder.LogoIndexFor(url);
                FrameworkElement siteIcon = logo >= 0 ? Logo(logo, 20) : Glyph("\uE774", 16, "Dim");
                entries.Add((url, RuleRow(Pair(Row(siteIcon.Space(r: 10), Text(url)), tag), locked, () =>
                {
                    draft = exceptions ? (draft ?? p) with { Exceptions = p.Exceptions.Except([url]).ToArray() } :
                        (draft ?? p) with { Sites = p.Sites.Except([url]).ToArray() };
                    Draw();
                }, morePresets)));
            }
        }
        if (entries.Count > 0)
        {
            var rowsHost = Stack();
            var matchCount = Text("", 12, "Dim");
            matchCount.VerticalAlignment = VerticalAlignment.Center;
            var searchBox = Field(profileSearch, 128);
            System.Windows.Automation.AutomationProperties.SetName(searchBox, "Search profile rules");
            string hint = section == 0 ? "Search apps in this profile" : "Search domains in this profile";
            void FilterRows()
            {
                profileSearch = searchBox.Text;
                string q = profileSearch.Trim();
                rowsHost.Children.Clear();
                int shown = 0;
                foreach (var entry in entries)
                {
                    if (q.Length > 0 && !entry.SearchText.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                    rowsHost.Children.Add(entry.Row);
                    shown++;
                }
                if (shown == 0)
                    rowsHost.Children.Add(Text(section == 0 ? "No matching apps in this profile." : "No matching domains in this profile.", 13, "Dim").Space(t: 10, b: 10));
                matchCount.Text = q.Length > 0 ? $"{shown} of {entries.Count}" : "";
            }
            searchBox.TextChanged += (_, _) => FilterRows();
            panel.Children.Add(Pair(SearchField(searchBox, hint).Space(r: 10), matchCount).Space(t: 2, b: 6));
            FilterRows();
            panel.Children.Add(InnerScroll(rowsHost, CompactLayout ? 230 : 340));
        }
        body.Children.Add(Surface(panel));
        return body;
    }

    private static FrameworkElement RuleRow(FrameworkElement line, bool locked, Action remove, bool compact = false)
    {
        var control = locked ? (FrameworkElement)Glyph("\uE72E", 15, "Amber") : Link("Remove", remove);
        double pad = compact ? 4 : 6;
        return Stack(Line(), Pair(line, control.Space(l: 16)).Space(t: pad, b: pad));
    }

    private async Task AddApp(string path)
    {
        try
        {
            var a = await Task.Run(() => ProcessFingerprintMatcher.Inspect(path));
            ProcessFingerprintMatcher.Validate(a);
            if (Active is { } s && (draft == null || draft.Id == s.Profile.Id)) await Send(new(Op.Add, s.Id, new() { Apps = [a] }));
            else
            {
                var p = draft ?? Selected;
                draft = p with { Apps = p.Apps.Where(x => x.Key != a.Key).Append(a).ToArray() };
                Draw();
            }
        }
        catch (Exception e) { Toast(e.Message); }
    }

    private async void Pick(bool installed)
    {
        var search = Field();
        var results = Stack(Text("Reading applications…", 14, "Dim"));
        var dialog = Dialog(installed ? "Installed apps" : "Running apps", Stack(Label("Filter by name"), search.Space(b: 12), results));
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                string[] files = await Task.Run(() => installed ? InstalledAppScanner.Installed() : InstalledAppScanner.Running());
                void List()
                {
                    results.Children.Clear();
                    foreach (var file in files.Where(x => Path.GetFileName(x).Contains(search.Text, StringComparison.OrdinalIgnoreCase)))
                    {
                        var btn = Btn("", () => { dialog.Close(); _ = AddApp(file); }).Space(b: 5);
                        btn.Content = Row(new Image { Source = InstalledAppScanner.IconFor(file), Width = 24, Height = 24 }.Space(r: 10),
                            Text(Path.GetFileName(file), 14, "Ink", true));
                        btn.ToolTip = file;
                        btn.HorizontalContentAlignment = HorizontalAlignment.Left;
                        results.Children.Add(btn);
                    }
                    if (results.Children.Count == 0) results.Children.Add(Text("No matches. Try Browse .exe.", 14, "Dim"));
                }
                search.TextChanged += (_, _) => List(); List();
            }
            catch (Exception ex) { dialog.Close(); Toast(ex.Message); }
        };
        await Task.Yield();
        dialog.ShowDialog();
    }
}
