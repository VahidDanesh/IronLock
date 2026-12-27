using IronLock.Service;
using System.Security.AccessControl;
using System.Text;

namespace IronLock.Shared.Tests;

public sealed class HostsFileEnforcerTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("IronLock-hosts-");
    private string Hosts => Path.Combine(folder.FullName, "hosts");
    private static readonly byte[] Original = Encoding.UTF8.GetBytes("# local café\r\n127.0.0.1 localhost");

    private string Permissions()
    {
        var rules = new FileInfo(Hosts).GetAccessControl()
            .GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(r => $"{r.IdentityReference}|{r.AccessControlType}|{r.FileSystemRights}|{r.IsInherited}")
            .OrderBy(x => x, StringComparer.Ordinal);
        return string.Join(";", rules);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatsAppAddAndRemovePreservesFileAndPermissions(bool readOnly)
    {
        File.WriteAllBytes(Hosts, Original);
        new FileInfo(Hosts).IsReadOnly = readOnly;
        var attributes = File.GetAttributes(Hosts);
        var permissions = Permissions();
        var whatsapp = BuiltInPresets.All.Single(p => p.Name == "WhatsApp");
        var plan = EnforcementPlan.From([new BlockProfile { Sites = whatsapp.Sites }]);
        var blocked = HostsFileRewriter.Rewrite(Original, plan.Hosts);
        HostsFileEnforcer.Replace(Hosts, true, Original, blocked);
        Assert.Contains("0.0.0.0 web.whatsapp.com", File.ReadAllText(Hosts));
        Assert.Equal(attributes, File.GetAttributes(Hosts));
        Assert.Equal(permissions, Permissions());
        HostsFileEnforcer.Replace(Hosts, true, blocked, HostsFileRewriter.Rewrite(blocked, []));
        Assert.Equal(Original, File.ReadAllBytes(Hosts));
        Assert.Equal(attributes, File.GetAttributes(Hosts));
        Assert.Equal(permissions, Permissions());
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public async Task TransientSharingViolationRetriesAndSucceeds()
    {
        File.WriteAllBytes(Hosts, Original);
        var blocked = HostsFileRewriter.Rewrite(Original, ["example.org"]);
        var hold = Task.Run(async () =>
        {
            using var reader = File.Open(Hosts, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            await Task.Delay(120);
        });
        await Task.Delay(25);
        HostsFileEnforcer.Replace(Hosts, true, Original, blocked);
        await hold;
        Assert.Contains("0.0.0.0 example.org", File.ReadAllText(Hosts));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public void FailureToReplaceRestoresReadOnlyAndKeepsOriginal()
    {
        File.WriteAllBytes(Hosts, Original);
        new FileInfo(Hosts).IsReadOnly = true;
        using (var reader = File.Open(Hosts, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var error = Record.Exception(() => HostsFileEnforcer.Replace(Hosts, true, Original, [1, 2, 3]));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        Assert.True(new FileInfo(Hosts).IsReadOnly);
        Assert.Equal(Original, File.ReadAllBytes(Hosts));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public void ConcurrentEditIsPreserved()
    {
        File.WriteAllBytes(Hosts, Original);
        new FileInfo(Hosts).IsReadOnly = true;
        Assert.Throws<IOException>(() => HostsFileEnforcer.Replace(Hosts, true, [], [1]));
        Assert.True(new FileInfo(Hosts).IsReadOnly);
        Assert.Equal(Original, File.ReadAllBytes(Hosts));
        Assert.Single(folder.GetFiles());
    }

    public void Dispose()
    {
        foreach (var file in folder.GetFiles())
        {
            file.IsReadOnly = false;
            file.Delete();
        }
        folder.Delete();
    }
}
