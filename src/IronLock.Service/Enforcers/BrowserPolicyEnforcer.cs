using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace IronLock.Service;

internal sealed class PolicyBackup
{
    public bool Existed { get; set; }
    public Dictionary<string, string> Original { get; set; } = [];
    public Dictionary<string, string> Owned { get; set; } = [];
}

internal sealed class BrowserPolicyEnforcer(StateRepository repo, RegistryKey? hive = null,
    string policyRoot = @"SOFTWARE\Policies\", bool notify = true)
{
    private readonly RegistryKey root = hive ?? Registry.LocalMachine;
    private readonly Dictionary<string, PolicyBackup> backups = repo.Load<Dictionary<string, PolicyBackup>>("policies");
    private const string DefaultPolicies = @"SOFTWARE\Policies\";
    private readonly string policies = policyRoot;
    private static readonly string[] Chromium = [@"Google\Chrome", @"Microsoft\Edge", @"BraveSoftware\Brave", "Vivaldi", @"Opera Software\Opera"];

    private const uint ForcePolicyRefresh = 1;
    private static int refreshing;
    private static long refreshVersion;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);
    [DllImport("userenv.dll")]
    private static extern bool RefreshPolicyEx(bool machine, uint options);

    private static void NotifyPolicyChange()
    {
        Interlocked.Increment(ref refreshVersion);
        StartRefreshLoop();
    }

    private static void StartRefreshLoop()
    {
        if (Interlocked.CompareExchange(ref refreshing, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            long handled = 0;
            try
            {
                while (true)
                {
                    handled = Volatile.Read(ref refreshVersion);
                    SendMessageTimeout(new(0xffff), 0x1a, IntPtr.Zero, "Policy", 2, 250, out _);
                    RefreshPolicyEx(true, ForcePolicyRefresh);
                    if (handled == Volatile.Read(ref refreshVersion)) break;
                }
            }
            catch (Exception) { /* Best-effort OS notification; registry state is already committed. */ }
            finally
            {
                Volatile.Write(ref refreshing, 0);
                if (Volatile.Read(ref refreshVersion) != handled) StartRefreshLoop();
            }
        });
    }

    public void Apply(EnforcementPlan plan)
    {
        bool changed = false;
        List<Exception> errors = [];
        void Set(string path, string[] values)
        {
            try { changed |= Reconcile(policies + path, values); }
            catch (Exception e) { errors.Add(e); }
        }
        foreach (var browser in Chromium)
        {
            Pair(browser + @"\URLBlocklist", browser + @"\URLAllowlist", plan.Block, plan.Allow);
        }
        Pair(@"Mozilla\Firefox\WebsiteFilter\Block", @"Mozilla\Firefox\WebsiteFilter\Exceptions",
            plan.Block.Select(DomainNormalizer.Firefox).ToArray(), plan.Allow.Select(DomainNormalizer.Firefox).ToArray());
        void Pair(string block, string allow, string[] blocked, string[] allowed)
        {
            // Adding exceptions alongside an administrator's blocklist might relax
            // corporate rules. Avoid writing either half of such a pair.
            try
            {
                if (allowed.Length != 0 && HasExternalValues(policies + block))
                {
                    Set(allow, []);
                    Set(block, []);
                    errors.Add(new IOException("Existing managed rules conflict with exceptions for " + block));
                    return;
                }
                Set(block, blocked);
                Set(allow, allowed);
            }
            catch (Exception e) { errors.Add(e); }
        }
        // A finished or missing lock must not leave the study-mode block-all rule,
        // even when the ownership journal is gone, no longer matches, or another browser errored.
        if (!StudyModeLeftovers.PlanNeedsStudyBlock(plan))
        {
            try { changed |= RemoveStudyLeftovers(root, policies, notify: false); }
            catch (Exception e) { errors.Add(e); }
        }
        if (changed && notify) NotifyPolicyChange();
        if (errors.Count > 0) throw new IOException("Browser policy: " + errors[0].Message);
    }

    internal static bool HasStudyLeftovers(RegistryKey? hive = null, string policyRoot = DefaultPolicies)
    {
        var keyRoot = hive ?? Registry.LocalMachine;
        foreach (var browser in Chromium)
            if (ContainsValue(keyRoot, policyRoot + browser + @"\URLBlocklist", StudyModeLeftovers.ChromiumBlock))
                return true;
        return ContainsValue(keyRoot, policyRoot + @"Mozilla\Firefox\WebsiteFilter\Block", StudyModeLeftovers.FirefoxBlock);
    }

    // Remove only the study-mode block-all value and the allow list paired with it.
    // Other administrator values stay in place.
    internal static bool RemoveStudyLeftovers(RegistryKey? hive = null, string policyRoot = DefaultPolicies, bool notify = true)
    {
        var keyRoot = hive ?? Registry.LocalMachine;
        bool changed = false;
        foreach (var browser in Chromium)
            changed |= RemoveStudyPair(keyRoot, policyRoot, browser + @"\URLBlocklist",
                browser + @"\URLAllowlist", StudyModeLeftovers.ChromiumBlock);
        changed |= RemoveStudyPair(keyRoot, policyRoot, @"Mozilla\Firefox\WebsiteFilter\Block",
            @"Mozilla\Firefox\WebsiteFilter\Exceptions", StudyModeLeftovers.FirefoxBlock);
        if (changed && notify) NotifyPolicyChange();
        return changed;
    }

    private static bool ContainsValue(RegistryKey keyRoot, string path, string value)
    {
        using var key = keyRoot.OpenSubKey(path);
        return key != null && key.GetValueNames().Any(name => Equals(key.GetValue(name), value));
    }

    private static bool RemoveStudyPair(RegistryKey keyRoot, string policyRoot, string blockSubPath, string allowSubPath, string blockAll)
    {
        string blockPath = policyRoot + blockSubPath;
        string allowPath = policyRoot + allowSubPath;
        bool changed = DeleteMatching(keyRoot, blockPath, blockAll, out bool hadBlockAll);
        if (hadBlockAll) changed |= DeleteAllStrings(keyRoot, allowPath);
        string stopAt = policyRoot.TrimEnd('\\');
        DeleteEmptyKey(keyRoot, blockPath, stopAt);
        DeleteEmptyKey(keyRoot, allowPath, stopAt);
        return changed;
    }

    private static bool DeleteMatching(RegistryKey keyRoot, string path, string value, out bool found)
    {
        found = false;
        using var key = keyRoot.OpenSubKey(path, true);
        if (key == null) return false;
        bool changed = false;
        foreach (string name in key.GetValueNames())
        {
            if (!Equals(key.GetValue(name), value)) continue;
            found = true;
            key.DeleteValue(name, false);
            changed = true;
        }
        return changed;
    }

    private static bool DeleteAllStrings(RegistryKey keyRoot, string path)
    {
        using var key = keyRoot.OpenSubKey(path, true);
        if (key == null) return false;
        bool changed = false;
        foreach (string name in key.GetValueNames())
        {
            if (key.GetValue(name) is not string) continue;
            key.DeleteValue(name, false);
            changed = true;
        }
        return changed;
    }

    private static void DeleteEmptyKey(RegistryKey keyRoot, string path, string stopAt)
    {
        using (var key = keyRoot.OpenSubKey(path))
            if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) return;
        keyRoot.DeleteSubKey(path, false);
        DeleteEmptyParents(keyRoot, path, stopAt);
    }

    private bool HasExternalValues(string path)
    {
        using var key = root.OpenSubKey(path);
        if (key == null) return false;
        backups.TryGetValue(path, out var b);
        return key.GetValueNames().Any(k => b == null || !b.Owned.TryGetValue(k, out var value) ||
            !Equals(key.GetValue(k), value));
    }

    // Append only to free numbered slots. Persist ownership before touching the
    // registry, and never revert another administrator's subsequent edit.
    private bool Reconcile(string path, string[] desired)
    {
        if (desired.Length == 0 && !backups.ContainsKey(path)) return false;
        using var existing = root.OpenSubKey(path);
        if (!backups.TryGetValue(path, out var b))
        {
            b = new() { Existed = existing != null };
            if (existing != null)
                foreach (string name in existing.GetValueNames())
                    if (existing.GetValue(name) is string v) b.Original[name] = v;
            backups.Add(path, b);
            repo.Save("policies", backups);
        }
        if (existing == null && desired.Length == 0)
        {
            backups.Remove(path);
            repo.Save("policies", backups);
            return false;
        }
        bool changed = false;
        bool remove;
        using (var key = root.CreateSubKey(path))
        {
            var taken = key.GetValueNames().ToHashSet();
            var missing = desired.ToHashSet();
            bool journalChanged = false;
            foreach (var pair in b.Owned.ToArray())
            {
                var current = key.GetValue(pair.Key);
                if (current is null || Equals(current, pair.Value))
                {
                    if (missing.Remove(pair.Value))
                    {
                        if (current == null) { key.SetValue(pair.Key, pair.Value); changed = true; }
                        taken.Add(pair.Key);
                        continue;
                    }
                    if (current != null) { key.DeleteValue(pair.Key, false); changed = true; }
                    taken.Remove(pair.Key);
                }
                b.Owned.Remove(pair.Key);
                journalChanged = true;
            }
            foreach (string name in taken)
                if (key.GetValue(name) is string value) missing.Remove(value);
            int i = 1;
            var additions = new Dictionary<string, string>();
            foreach (var v in missing)
            {
                while (taken.Contains(i.ToString()) || b.Original.ContainsKey(i.ToString())) i++;
                if (i > 1000) throw new IOException("Browser list is full.");
                string name = (i++).ToString();
                additions[name] = v;
            }
            foreach (var pair in additions) b.Owned[pair.Key] = pair.Value;
            if (journalChanged || additions.Count > 0) repo.Save("policies", backups);
            foreach (var pair in additions)
            {
                if (key.GetValue(pair.Key) != null) continue;
                key.SetValue(pair.Key, pair.Value);
                changed = true;
            }
            remove = !b.Existed && key.ValueCount == 0 && key.SubKeyCount == 0;
        }
        if (remove) root.DeleteSubKey(path, false);
        if (desired.Length == 0)
        {
            backups.Remove(path);
            repo.Save("policies", backups);
            DeleteEmptyParents(root, path, policies.TrimEnd('\\'));
        }
        return changed;
    }

    private static void DeleteEmptyParents(RegistryKey keyRoot, string path, string stopAt)
    {
        // WebsiteFilter and similar containers are created with the block list.
        // Remove empty parents that IronLock created, without touching unrelated policy keys.
        var current = path;
        while (current.Contains('\\'))
        {
            current = current[..current.LastIndexOf('\\')];
            if (current.Equals(stopAt, StringComparison.OrdinalIgnoreCase) ||
                current.Equals(@"SOFTWARE\Policies", StringComparison.OrdinalIgnoreCase)) break;
            using var key = keyRoot.OpenSubKey(current);
            if (key == null || key.ValueCount != 0 || key.SubKeyCount != 0) break;
            keyRoot.DeleteSubKey(current, false);
        }
    }
}
