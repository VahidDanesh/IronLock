using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace IronLock.App;

internal static class BrowserTabSweeper
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);

    private static PropertyCondition Is(ControlType type) => new(AutomationElement.ControlTypeProperty, type);
    private static bool InBrowserChrome(AutomationElement element)
    {
        // Page content can expose controls with the same names as browser controls.
        var walker = TreeWalker.ControlViewWalker;
        for (int depth = 0; depth < 24; depth++)
        {
            element = walker.GetParent(element);
            if (element == null || element.Current.ControlType == ControlType.Document) return false;
            if (element.Current.ControlType == ControlType.Window) return true;
        }
        return false;
    }
    private static readonly System.Windows.Automation.Condition EditOrCombo = new OrCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox));

    private static bool Address(AutomationElement el) =>
        BrowserSupport.AddressBar(el.Current.AutomationId, el.Current.ClassName,
            el.Current.Name, el.Current.AcceleratorKey);

    private static bool TryNormalizeBrowserUrl(string raw, out string address)
    {
        address = "";
        string trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.Contains(' ')) return false;
        try
        {
            address = DomainNormalizer.Normalize(trimmed.Split('?', '#')[0]);
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    // No global keystrokes: invoke only a verified selected tab's own Close button.
    private static bool Close(AutomationElement root, IntPtr hwnd, Func<bool> addressUnchanged,
        Func<bool> stillBlocked)
    {
        var tabs = root.FindAll(TreeScope.Descendants, Is(ControlType.TabItem)).Cast<AutomationElement>()
            .Where(t => !t.Current.IsOffscreen && InBrowserChrome(t)).ToArray();
        if (tabs.Length == 0) return false;
        var tab = tabs.Length == 1
            ? tabs[0]
            : tabs.SingleOrDefault(t => t.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var p) &&
                ((SelectionItemPattern)p).Current.IsSelected);
        if (tab == null || (tabs.Length >= 2 && !tabs.Any(other => other != tab && other.Current.ClassName == tab.Current.ClassName)))
            return false;
        var close = tab.FindAll(TreeScope.Descendants, Is(ControlType.Button)).Cast<AutomationElement>()
            .FirstOrDefault(x => x.Current.Name is "Close tab" or "Close" || x.Current.AutomationId == "TabCloseButton");
        if (close == null || !close.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke) ||
            !addressUnchanged() || GetForegroundWindow() != hwnd || !stillBlocked()) return false;
        ((InvokePattern)invoke).Invoke();
        return true;
    }

    public static (string[] Profiles, bool Closed) Observe(State state, Func<State> latest)
    {
        List<string> profiles = [];
        bool closed = false;
        try
        {
            var hwnd = GetForegroundWindow();
            GetWindowThreadProcessId(hwnd, out int pid);
            if (pid == Environment.ProcessId || pid == 0) return ([], false);
            using var process = Process.GetProcessById(pid);
            bool browser = BrowserSupport.IsBrowser(process.ProcessName + ".exe");
            string? address = null;
            if (browser)
            {
                var root = AutomationElement.FromHandle(hwnd);
                var bar = root.FindAll(TreeScope.Descendants, EditOrCombo).Cast<AutomationElement>()
                    .FirstOrDefault(e => !e.Current.IsOffscreen && !e.Current.HasKeyboardFocus && Address(e) && InBrowserChrome(e));
                Func<bool>? addressUnchanged = null;
                if (bar != null && bar.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                {
                    string raw = ((ValuePattern)value).Current.Value;
                    if (TryNormalizeBrowserUrl(raw, out var normalized))
                    {
                        address = normalized;
                        addressUnchanged = () => !bar.Current.HasKeyboardFocus &&
                            ((ValuePattern)bar.GetCurrentPattern(ValuePattern.Pattern)).Current.Value == raw;
                    }
                }
                if (address == null)
                {
                    // Fallback for fullscreen or custom address bar layouts.
                    var doc = root.FindFirst(TreeScope.Descendants, Is(ControlType.Document));
                    if (doc != null && !doc.Current.IsOffscreen && doc.TryGetCurrentPattern(ValuePattern.Pattern, out var docValue))
                    {
                        string raw = ((ValuePattern)docValue).Current.Value;
                        if ((raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                             raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) &&
                            TryNormalizeBrowserUrl(raw, out var normalized))
                        {
                            address = normalized;
                            addressUnchanged = () =>
                                ((ValuePattern)doc.GetCurrentPattern(ValuePattern.Pattern)).Current.Value == raw;
                        }
                    }
                }
                if (address == null || addressUnchanged == null) return ([], false);
                // UI Automation can take longer than a pass activation or expiry.
                bool Blocked(State snapshot) => snapshot.Sessions.Any(x => x.Effective.Blocks(address));
                if (Blocked(state)) closed = Close(root, hwnd, addressUnchanged, () => Blocked(latest()));
            }
            AppRule? app = null;
            if (!browser && state.Budgets.Count > 0) app = ProcessFingerprintMatcher.Inspect(process.MainModule!.FileName, false);
            foreach (var b in state.Budgets)
            {
                var p = state.Profiles.First(x => x.Id == b.ProfileId);
                if ((address != null && p.Blocks(address)) || (app != null && p.Apps.Any(x => ProcessFingerprintMatcher.Matches(x, app))))
                    profiles.Add(p.Id.ToString());
            }
        }
        catch (Exception) { /* Unavailable, inaccessible or transitioning UI: leave it alone. */ }
        return (profiles.ToArray(), closed);
    }
}
