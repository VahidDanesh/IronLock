using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace IronLock.App;

internal static class InstalledAppScanner
{
    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static volatile Dictionary<string, string>? pathCache;
    private static int warming;

    public static ImageSource? IconFor(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return IconCache.GetOrAdd(path, static p =>
        {
            try
            {
                if (!File.Exists(p)) return null;
                using var icon = Icon.ExtractAssociatedIcon(p);
                if (icon == null) return null;
                var image = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                image.Freeze();
                return image;
            }
            catch { return null; }
        });
    }

    public static string? CachedPath(string? exeName)
    {
        if (string.IsNullOrWhiteSpace(exeName) || pathCache is not { } cache) return null;
        return cache.GetValueOrDefault(exeName);
    }

    public static bool EnsurePathCache(Action onReady)
    {
        if (pathCache != null) return true;
        if (Interlocked.CompareExchange(ref warming, 1, 0) != 0) return false;
        _ = Task.Run(() =>
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Add(string? p)
            {
                if (string.IsNullOrWhiteSpace(p) || !File.Exists(p)) return;
                map.TryAdd(Path.GetFileName(p), p);
            }
            try
            {
                Add(Environment.ProcessPath);
                foreach (var p in Process.GetProcesses())
                    using (p)
                    {
                        try { if (p.SessionId != 0 && p.MainModule is { } m) Add(m.FileName); }
                        catch { }
                    }
                foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                {
                    using var appPaths = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                    foreach (string key in appPaths?.GetSubKeyNames() ?? [])
                    {
                        try
                        {
                            using var sub = appPaths!.OpenSubKey(key);
                            if (sub?.GetValue(null) is string value) Add(value.Trim('"'));
                        }
                        catch { }
                    }
                }
                foreach (var p in Installed()) Add(p);
                foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
                {
                    var root = Environment.GetFolderPath(folder);
                    if (string.IsNullOrWhiteSpace(root)) continue;
                    foreach (var exe in BuiltInPresets.All.SelectMany(x => x.Apps).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                        Add(Path.Combine(root, exe.Equals("Telegram.exe", StringComparison.OrdinalIgnoreCase) ? "Telegram Desktop" : Path.GetFileNameWithoutExtension(exe), exe));
                }
            }
            catch { }
            pathCache = map;
            Interlocked.Exchange(ref warming, 0);
            try { onReady(); } catch { }
        });
        return false;
    }

    public static string[] Running()
    {
        List<string> paths = [];
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                try { if (p.SessionId != 0 && p.MainModule is { } m) paths.Add(m.FileName); }
                catch { /* protected process */ }
            }
        return Filter(paths);
    }

    private static string[] Filter(IEnumerable<string> paths) => paths.Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && !p.StartsWith(@"\\") && ProcessFingerprintMatcher.Safe(new(Path.GetFileName(p), p)))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();

    public static string[] Installed()
    {
        var results = new List<string>();
        object? shellObj = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType != null)
            {
                shellObj = Activator.CreateInstance(shellType);
                dynamic shell = shellObj!;
                foreach (var root in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
                {
                    string folder = Environment.GetFolderPath(root);
                    if (!Directory.Exists(folder)) continue;
                    foreach (string link in Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                    {
                        try
                        {
                            string? target = (string?)shell.CreateShortcut(link).TargetPath;
                            if (!string.IsNullOrWhiteSpace(target)) results.Add(target);
                        }
                        catch { }
                    }
                }
            }
        }
        finally
        {
            if (shellObj != null && System.Runtime.InteropServices.Marshal.IsComObject(shellObj))
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shellObj);
        }
        // Read registered MSIX package manifests for the current desktop account.
        using var packages = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
        foreach (string key in packages?.GetSubKeyNames() ?? [])
        {
            try
            {
                using var package = packages!.OpenSubKey(key);
                if (package?.GetValue("PackageRootFolder") is not string root) continue;
                var xml = XDocument.Load(Path.Combine(root, "AppxManifest.xml"));
                foreach (var item in xml.Descendants().Where(x => x.Name.LocalName == "Application"))
                    if (item.Attribute("Executable")?.Value is { } exe) results.Add(Path.Combine(root, exe));
            }
            catch { }
        }
        return Filter(results);
    }

    public static AppRule[] EnrichAll(AppRule[] rules)
    {
        string[] running = Running();
        string[]? installed = null;
        return rules.Select(r => Enrich(r, running, () => installed ??= Installed())).ToArray();
    }

    private static AppRule Enrich(AppRule rule, string[] running, Func<string[]> getInstalled)
    {
        if (rule.Hash != null) return rule;
        var path = running.FirstOrDefault(x => Path.GetFileName(x).Equals(rule.Name, StringComparison.OrdinalIgnoreCase));
        if (path == null)
        {
            path = getInstalled().FirstOrDefault(x => Path.GetFileName(x).Equals(rule.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86 })
            {
                if (path != null) break;
                var candidate = Path.Combine(Environment.GetFolderPath(folder),
                    rule.Name == "Telegram.exe" ? "Telegram Desktop" : Path.GetFileNameWithoutExtension(rule.Name), rule.Name);
                if (File.Exists(candidate)) { path = candidate; break; }
            }
        }
        if (path != null) try { return ProcessFingerprintMatcher.Inspect(path); } catch { }
        return rule;
    }
}
