using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace IronLock.Service;

internal sealed class HostsFileEnforcer : IDisposable
{
    private static readonly string FilePath = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
    private readonly FileSystemWatcher watch = new(Path.GetDirectoryName(FilePath)!, "hosts");
    private readonly StateRepository repo;
    private bool managed;
    private int dirty = 1;
    public bool Dirty => Interlocked.Exchange(ref dirty, 0) != 0;

    [DllImport("dnsapi.dll")]
    private static extern bool DnsFlushResolverCache();

    public HostsFileEnforcer(StateRepository repo)
    {
        this.repo = repo;
        managed = repo.Load<bool>("hosts-managed");
        watch.Changed += Changed;
        watch.Renamed += Changed;
        watch.Created += Changed;
        watch.Deleted += Changed;
        watch.EnableRaisingEvents = true;
    }

    private void Changed(object sender, FileSystemEventArgs e) => Interlocked.Exchange(ref dirty, 1);

    internal static bool HasLeftoverSection()
    {
        if (!File.Exists(FilePath)) return false;
        return File.ReadAllBytes(FilePath).AsSpan()
            .IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.Start)) >= 0;
    }

    // Remove the IRONLOCK hosts section even when this install no longer owns it.
    internal static bool RemoveLeftoverSection()
    {
        bool exists = File.Exists(FilePath);
        if (!exists) return false;
        if (File.GetAttributes(FilePath).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to replace a redirected hosts file.");
        byte[] old = File.ReadAllBytes(FilePath);
        if (old.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.Start)) < 0 &&
            old.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.End)) < 0)
            return false;
        byte[] bytes = HostsFileRewriter.Rewrite(old, []);
        if (old.AsSpan().SequenceEqual(bytes)) return false;
        Replace(FilePath, true, old, bytes);
        DnsFlushResolverCache();
        return true;
    }

    public void Apply(string[] hosts)
    {
        if (hosts.Length == 0)
        {
            RemoveLeftoverSection();
            if (managed)
            {
                repo.Save("hosts-managed", false);
                managed = false;
            }
            return;
        }
        bool exists = File.Exists(FilePath);
        if (exists && File.GetAttributes(FilePath).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Refusing to replace a redirected hosts file.");
        byte[] old = exists ? File.ReadAllBytes(FilePath) : [];
        if (!managed)
        {
            // A leftover section from an earlier install is not a reason to keep
            // blocking. Remove it, then take ownership for the current lock.
            if (old.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.Start)) >= 0 ||
                old.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(HostsFileRewriter.End)) >= 0)
            {
                RemoveLeftoverSection();
                exists = File.Exists(FilePath);
                old = exists ? File.ReadAllBytes(FilePath) : [];
            }
            repo.Save("hosts-managed", true);
            managed = true;
        }
        var bytes = HostsFileRewriter.Rewrite(old, hosts);
        if (!old.AsSpan().SequenceEqual(bytes))
        {
            Replace(FilePath, exists, old, bytes);
            DnsFlushResolverCache();
        }
    }

    internal static void Replace(string path, bool exists, byte[] old, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes);
                f.Flush(true);
            }
            if (exists)
            {
                var original = File.GetAttributes(path);
                var security = new FileInfo(path).GetAccessControl();
                if (original.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Refusing to replace a redirected hosts file.");
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(old))
                    throw new IOException("Concurrent hosts update. Retrying.");
                Commit(temp, path, original);
                // ReplaceFileW can duplicate inherited ACEs as explicit on elevated hosts.
                // Reapply only explicit rules and the protection flag so NTFS re-derives
                // inherited ACEs cleanly with identical IsInherited flags.
                var restored = new FileSecurity();
                restored.SetAccessRuleProtection(security.AreAccessRulesProtected, preserveInheritance: false);
                foreach (FileSystemAccessRule rule in security.GetAccessRules(
                    includeExplicit: true, includeInherited: false,
                    typeof(System.Security.Principal.SecurityIdentifier)))
                    restored.AddAccessRule(rule);
                new FileInfo(path).SetAccessControl(restored);
            }
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static bool IsSharingViolation(IOException ex)
    {
        int code = ex.HResult & 0xFFFF;
        return code is 32 or 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
    }

    private static void Commit(string temp, string path, FileAttributes original)
    {
        // Windows denies replacement of a read-only destination even for SYSTEM.
        // Keep the original DACL and limit the attribute change to the actual swap.
        var backup = temp + ".previous";
        bool readOnly = original.HasFlag(FileAttributes.ReadOnly);
        if (readOnly) File.SetAttributes(path, original & ~FileAttributes.ReadOnly);
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Replace(temp, path, backup);
                    break;
                }
                catch (IOException ex) when (attempt < 5 && IsSharingViolation(ex))
                {
                    Thread.Sleep(60 * attempt);
                }
            }
        }
        catch
        {
            if (!File.Exists(path) && File.Exists(backup)) File.Move(backup, path);
            throw;
        }
        finally
        {
            var current = File.GetAttributes(path);
            if (!current.HasFlag(FileAttributes.ReparsePoint) && current != original)
                File.SetAttributes(path, original);
        }
        File.Delete(backup);
    }
    public void Dispose() => watch.Dispose();
}
