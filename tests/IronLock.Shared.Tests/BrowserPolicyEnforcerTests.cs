using IronLock.Service;
using Microsoft.Win32;

namespace IronLock.Shared.Tests;

public sealed class BrowserPolicyEnforcerTests : IDisposable
{
    private readonly string testRoot = $@"SOFTWARE\IronLockTests\{Guid.NewGuid():N}\";
    private string RootKey => testRoot.TrimEnd('\\');

    [Fact]
    public void ApplyAndClearRemovesAllOwnedChromePoliciesAndEmptyKeys()
    {
        using var repo = new StateRepository(simulation: true);
        var enforcer = new BrowserPolicyEnforcer(repo, Registry.CurrentUser, testRoot, notify: false);

        enforcer.Apply(new([], ["reddit.com", "youtube.com/shorts"], [], []));
        using (var block = Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLBlocklist"))
        {
            Assert.NotNull(block);
            var values = block.GetValueNames().Select(n => (string?)block.GetValue(n)).ToArray();
            Assert.Contains("reddit.com", values);
            Assert.Contains("youtube.com/shorts", values);
        }

        enforcer.Apply(new([], [], [], []));
        Assert.Null(Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLBlocklist"));
        Assert.Null(Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome"));
        Assert.Null(Registry.CurrentUser.OpenSubKey(testRoot + @"Google"));
    }

    [Fact]
    public void StudyLeftoverClearedEvenWhenJournalIsMissingAndOtherBrowserConflicts()
    {
        // Simulate a leftover study-mode block-all rule in Chrome with NO journal entry.
        using (var block = Registry.CurrentUser.CreateSubKey(testRoot + @"Google\Chrome\URLBlocklist"))
            block.SetValue("1", "*");
        using (var allow = Registry.CurrentUser.CreateSubKey(testRoot + @"Google\Chrome\URLAllowlist"))
            allow.SetValue("1", "github.com");

        // Simulate an unrelated corporate policy in Edge.
        using (var edgeBlock = Registry.CurrentUser.CreateSubKey(testRoot + @"Microsoft\Edge\URLBlocklist"))
            edgeBlock.SetValue("1", "corp-blocked.example");

        Assert.True(BrowserPolicyEnforcer.HasStudyLeftovers(Registry.CurrentUser, testRoot));

        using var repo = new StateRepository(simulation: true);
        var enforcer = new BrowserPolicyEnforcer(repo, Registry.CurrentUser, testRoot, notify: false);

        // Apply a plan that has an exception (triggers conflict error on Edge),
        // and verify Chrome's leftover study block is STILL cleared!
        Assert.Throws<IOException>(() => enforcer.Apply(new([], ["reddit.com"], ["reddit.com/r/matlab"], [])));
        Assert.False(BrowserPolicyEnforcer.HasStudyLeftovers(Registry.CurrentUser, testRoot));
        Assert.Null(Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLBlocklist"));
        Assert.Null(Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLAllowlist"));

        // Edge's external corporate rule must remain untouched.
        using var edgeAfter = Registry.CurrentUser.OpenSubKey(testRoot + @"Microsoft\Edge\URLBlocklist");
        Assert.Equal("corp-blocked.example", edgeAfter?.GetValue("1"));
    }

    [Fact]
    public void StudyCleanupKeepsNonStudyAdminValues()
    {
        using (var block = Registry.CurrentUser.CreateSubKey(testRoot + @"Google\Chrome\URLBlocklist"))
        {
            block.SetValue("1", "*");
            block.SetValue("2", "admin-only.example");
        }
        using (var allow = Registry.CurrentUser.CreateSubKey(testRoot + @"Google\Chrome\URLAllowlist"))
            allow.SetValue("1", "learn.microsoft.com");

        Assert.True(BrowserPolicyEnforcer.RemoveStudyLeftovers(Registry.CurrentUser, testRoot, notify: false));
        Assert.False(BrowserPolicyEnforcer.HasStudyLeftovers(Registry.CurrentUser, testRoot));
        using var after = Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLBlocklist");
        Assert.NotNull(after);
        Assert.Equal("admin-only.example", after.GetValue("2"));
        Assert.Null(after.GetValue("1"));
    }

    [Fact]
    public void ExternalValuesTriggerConflictWhenExceptionsArePresent()
    {
        using (var block = Registry.CurrentUser.CreateSubKey(testRoot + @"Google\Chrome\URLBlocklist"))
            block.SetValue("1", "corp.example");

        using var repo = new StateRepository(simulation: true);
        var enforcer = new BrowserPolicyEnforcer(repo, Registry.CurrentUser, testRoot, notify: false);

        var ex = Assert.Throws<IOException>(() =>
            enforcer.Apply(new([], ["reddit.com"], ["reddit.com/r/matlab"], [])));
        Assert.Contains("conflict", ex.Message, StringComparison.OrdinalIgnoreCase);

        using var after = Registry.CurrentUser.OpenSubKey(testRoot + @"Google\Chrome\URLBlocklist");
        Assert.Equal("corp.example", after?.GetValue("1"));
    }

    public void Dispose()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(RootKey, throwOnMissingSubKey: false); }
        catch (Exception) { }
    }
}
