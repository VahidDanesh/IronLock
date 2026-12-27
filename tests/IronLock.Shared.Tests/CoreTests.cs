namespace IronLock.Shared.Tests;

public class CoreTests
{
    private readonly State state = TestState.Create();
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0);
    private long time;
    private LockSession Start(LockOptions? options = null)
    {
        Tick(0);
        Send(new(Op.Start, state.Profiles[0].Id, Options: options ?? new()));
        return state.Sessions.Single();
    }

    private void Send(Request r) => LockTimerStateMachine.Apply(state, r, Now);
    private void Tick(int s, int hours = 0) =>
        LockTimerStateMachine.Advance(state, time += s * 1000L, "boot", Now.AddHours(hours));

    [Theory]
    [InlineData(Tier.Heavy)]
    [InlineData(Tier.Frozen)]
    public void TimeAndAuthority(Tier tier)
    {
        var s = Start(new(60, tier, Confirmation: "LOCK"));
        Tick(60, 4);
        Assert.Equal(3540, s.Remaining);
        Request[] invalid = [new(Op.Cancel,s.Id,Text:"CANCEL"), new(Op.Extend,s.Id, Minutes:-1),
            new(Op.Upgrade,s.Id,Options:new(1,Tier.Standard)),
            new(Op.SaveProfile,Profile:s.Profile with { Sites=[] }), new(Op.RemoveProfile,s.Profile.Id),
            new(Op.Add,s.Id,new() { Exceptions=["x.com"] }),new((Op)500,s.Id)];
        foreach (var r in invalid) Assert.Throws<InvalidOperationException>(() => Send(r));
        if (tier == Tier.Heavy)
            Assert.Throws<InvalidOperationException>(() => Send(new(Op.PreparePass, s.Id, Options: new(Pass: new(30)))));
        else
        {
            Assert.Equal(300, s.Bank);
            Send(new(Op.PreparePass, s.Id));
        }
        Send(new(Op.Add, s.Id, new() { Apps = [new("Discord.exe")], Sites = ["news.ycombinator.com"] }));
        Send(new(Op.Extend, s.Id, Minutes: 15));
        Assert.Equal(4440, s.Remaining);
        Assert.Contains("news.ycombinator.com", s.Effective.Sites);
        Assert.Contains("x.com", s.Effective.Sites);
        Assert.Contains(s.Effective.Apps, x => x.Name == "Discord.exe");
        Assert.DoesNotContain("news.ycombinator.com", state.Profiles[0].Sites);
    }

    [Fact]
    public void SafetyCapAndConfirmation()
    {
        Assert.Throws<InvalidOperationException>(() => Start(new(60, Tier.Frozen)));
        Assert.Throws<InvalidOperationException>(() => Start(new(1441, Tier.Frozen, Confirmation: "LOCK")));
        var s = Start(new(1440, Tier.Frozen, Confirmation: "LOCK"));
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.Extend, s.Id, Minutes: 1)));
        Assert.Equal(300, s.Bank);
    }

    [Fact]
    public void FrozenAllowsOneFiveMinuteBreakEachWeek()
    {
        var s = Start(new(60, Tier.Frozen, Confirmation: "LOCK"));
        Assert.True(LockTimerStateMachine.CanUse(state, s, Now));
        Assert.Equal(300, s.Bank);
        Send(new(Op.PreparePass, s.Id));
        Send(new(Op.ActivatePass, s.Id, Items: ["x.com"]));
        Assert.True(s.ActivePass);
        Assert.Equal(LockTimerStateMachine.WeekOf(Now), state.FrozenBreakWeek);
        Tick(300);
        Assert.False(s.ActivePass);
        Assert.False(LockTimerStateMachine.CanUse(state, s, Now));
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.PreparePass, s.Id)));
        Tick(s.Remaining);
        Assert.Empty(state.Sessions);
        var again = Start(new(60, Tier.Frozen, Confirmation: "LOCK"));
        Assert.Equal(0, again.Bank);
        Assert.False(LockTimerStateMachine.CanUse(state, again, Now));
        LockTimerStateMachine.Advance(state, time += 1000, "boot", Now.AddDays(7));
        Assert.True(LockTimerStateMachine.CanUse(state, again, Now.AddDays(7)));
        Assert.Equal(300, again.Bank);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkedInPassReleasesFeedAndRestoresHostsOnRelock(bool parentRule)
    {
        const string host = "www.linkedin.com";
        var s = Start(new(60, Pass: new(5, Guard: false)));
        Send(new(Op.Add, s.Id, new() { Sites = parentRule ? ["linkedin.com", host] : [host] }));
        var before = EnforcementPlan.From([s.Effective]);
        var file = HostsFileRewriter.Rewrite([], before.Hosts);
        Assert.Contains(host, before.Hosts);
        Send(new(Op.PreparePass, s.Id));
        Send(new(Op.ActivatePass, s.Id, Items: [host]));
        var plan = EnforcementPlan.From([s.Effective]);
        Assert.False(s.Effective.Blocks(host + "/feed"));
        Assert.True(s.Effective.Blocks("x.com"));
        Assert.DoesNotContain(host, plan.Block);
        Assert.DoesNotContain(host, plan.Hosts);
        Assert.Contains("x.com", plan.Hosts);
        if (parentRule)
        {
            Assert.Contains(host, plan.Allow);
            Assert.True(s.Effective.Blocks("jobs.linkedin.com"));
        }
        var open = HostsFileRewriter.Rewrite(file, plan.Hosts);
        Assert.DoesNotContain(" " + host + "\r\n", System.Text.Encoding.Latin1.GetString(open));
        Send(new(Op.Relock, s.Id));
        Assert.True(s.Effective.Blocks(host + "/feed"));
        Assert.Equal(file, HostsFileRewriter.Rewrite(open, EnforcementPlan.From([s.Effective]).Hosts));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    public void TargetedPass(int minutes)
    {
        var s = Start(new(600, Pass: new(minutes)));
        var activate = new Request(Op.ActivatePass, s.Id, Items: ["app:telegram.exe", "web.telegram.org"]);
        Send(new(Op.PreparePass, s.Id));
        Assert.Throws<InvalidOperationException>(() => Send(activate));
        Tick(10);
        Send(activate);
        var plan = EnforcementPlan.From([s.Effective]);
        Assert.DoesNotContain("web.telegram.org", plan.Hosts);
        Assert.False(s.Effective.Blocks("web.telegram.org"));
        Assert.True(s.Effective.Blocks("twitter.com"));
        Assert.Contains("x.com", plan.Hosts);
        Assert.DoesNotContain(plan.Apps, x => x.Name == "Telegram.exe");
        Tick(minutes * 60 - 1, -8);
        Assert.Equal(1, s.Bank);
        Tick(1);
        Assert.True(s.Effective.Blocks("web.telegram.org"));
        Assert.Contains(s.Effective.Apps, x => x.Name == "Telegram.exe");
        Assert.Throws<InvalidOperationException>(() => Send(activate));
    }

    [Fact]
    public void SplitNetFocusUsesMonotonicCooldown()
    {
        var s = Start(new(600, Pass: new(30, 2, 60, false, true)));
        var activate = new Request(Op.ActivatePass, s.Id, Items: ["x.com"]);
        Send(activate);
        Tick(480);
        Send(new(Op.Relock, s.Id));
        Assert.Equal(1320, s.Bank);
        Assert.Equal(36000, s.Remaining);
        Tick(3599, 5);
        Assert.Throws<InvalidOperationException>(() => Send(activate));
        Tick(1);
        Send(activate);
        Tick(1325);
        Assert.False(s.ActivePass);
        Assert.Equal(32395, s.Remaining);
    }

    [Fact]
    public void RebootAndRoundTrip()
    {
        var s = Start(new(Pass: new(15, Guard: false)));
        Send(new(Op.ActivatePass, s.Id, Items: ["x.com"]));
        Tick(32);
        var copy = PipeProtocol.Copy(state);
        LockTimerStateMachine.Advance(copy, 500000, "newboot", Now.AddDays(2));
        Assert.Equal(3568, copy.Sessions.Single().Remaining);
        Assert.Equal(0, copy.Sessions.Single().Bank);
    }

    [Fact]
    public void EmergencyRequiresBothSteps()
    {
        var s = Start(new(Emergency: true, Tier: Tier.Heavy));
        Send(new(Op.Challenge, s.Id));
        Assert.Equal(120, s.Challenge!.Length);
        Send(new(Op.Answer, s.Id, Text: s.Challenge));
        Tick(299);
        Assert.Throws<InvalidOperationException>(() => Send(new(Op.Escape, s.Id)));
        Tick(1);
        Send(new(Op.Escape, s.Id));
        Assert.Empty(state.Sessions);
    }

    [Fact]
    public void PresetsAndPolicy()
    {
        Assert.Equal(10, BuiltInPresets.Social.Length);
        Assert.Equal(12, BuiltInPresets.All.Length);
        Assert.Contains(BuiltInPresets.All, p => p.Name == "Facebook");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "TikTok");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "Reddit");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "Snapchat");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "LinkedIn");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "Shopping");
        Assert.Contains(BuiltInPresets.All, p => p.Name == "YouTube videos");
        Assert.Empty(BuiltInPresets.YouTubeVideo.Apps);
        var yt = new BlockProfile { Sites = BuiltInPresets.YouTubeVideo.Sites }.Normalize();
        Assert.True(yt.Blocks("www.youtube.com/watch?v=1"));
        Assert.True(yt.Blocks("m.youtube.com/shorts/123"));
        Assert.True(yt.Blocks("youtu.be/abc"));
        Assert.True(yt.Blocks("music.youtube.com"));
        Assert.Contains("music.youtube.com", EnforcementPlan.From([yt]).Hosts);
        Assert.DoesNotContain("youtube.com/shorts", BuiltInPresets.YouTubeVideo.Sites);
        Assert.Contains("amazon.com", BuiltInPresets.Shopping.Sites);
        Assert.Contains(BuiltInPresets.Shopping.Apps, a => a.Name == "WindowsShoppingApp.exe");
        var shop = new BlockProfile { Sites = BuiltInPresets.Shopping.Sites }.Normalize();
        Assert.True(shop.Blocks("www.amazon.com/gp/cart"));
        Assert.True(shop.Blocks("www.temu.com"));
        Assert.False(shop.Blocks("github.com"));
        var shorts = BuiltInPresets.All[2];
        Assert.Empty(shorts.Apps);
        var p = new BlockProfile { Sites = shorts.Sites }.Normalize();
        var plan = EnforcementPlan.From([p]);
        Assert.Empty(plan.Hosts);
        Assert.Contains("youtube.com/shorts", plan.Block);
        Assert.Equal("*://*.youtube.com/shorts*", DomainNormalizer.Firefox(plan.Block[0]));
        Assert.False(p.Blocks("youtube.com/watch?v=1"));
        Assert.True(p.Blocks("m.youtube.com/shorts/123"));
        Assert.False(p.Blocks("notyoutube.com/shorts"));
        var study = EnforcementPlan.From([state.Profiles[3]]);
        Assert.Contains("*", study.Block);
        Assert.Equal(state.Profiles[3].Exceptions, study.Allow);
        foreach (var profile in BuiltInPresets.Seed())
        {
            Assert.All(BuiltInPresets.Social, preset => Assert.True(preset.Selected(profile), profile.Name + " " + preset.Name));
            Assert.False(BuiltInPresets.Shopping.Selected(profile));
            Assert.False(BuiltInPresets.YouTubeVideo.Selected(profile));
            Assert.False(profile.Empty);
        }
        var gaming = BuiltInPresets.Seed()[2];
        Assert.Contains(gaming.Apps, a => a.Name == "Steam.exe");
        Assert.Contains("netflix.com", gaming.Sites);
        Assert.True(BuiltInPresets.Seed()[3].Study);
        var legacyGaming = new BlockProfile
        {
            Name = "Gaming & Entertainment",
            Apps = [new("Steam.exe"), new("Discord.exe")],
            Sites = ["twitch.tv", "store.steampowered.com", "discord.com", "netflix.com"]
        };
        Assert.True(BuiltInPresets.Social.All(p => p.Selected(BuiltInPresets.UpgradeDefaultPresets(legacyGaming))));
        Assert.False(BuiltInPresets.Shopping.Selected(BuiltInPresets.UpgradeDefaultPresets(legacyGaming)));
        var customGaming = legacyGaming.Add([new("CustomGame.exe")], []);
        Assert.Same(customGaming, BuiltInPresets.UpgradeDefaultPresets(customGaming));
        var previousSocial = BuiltInPresets.WithSocial(new() { Name = "Deep Work Default" });
        previousSocial = previousSocial with
        {
            Apps = previousSocial.Apps.Where(a => BuiltInPresets.LegacySocial.Any(p => p.Apps.Any(b => b.Key == a.Key))).ToArray(),
            Sites = previousSocial.Sites.Where(s => BuiltInPresets.LegacySocial.Any(p => p.Sites.Contains(s))).ToArray()
        };
        Assert.True(BuiltInPresets.Social.All(p => p.Selected(BuiltInPresets.UpgradeDefaultPresets(previousSocial))));
        Assert.False(BuiltInPresets.Shopping.Selected(BuiltInPresets.UpgradeDefaultPresets(previousSocial)));
    }

    [Fact]
    public void HandlesExceptions()
    {
        var p = new BlockProfile { Sites = ["reddit.com"], Exceptions = ["reddit.com/r/matlab"] }.Normalize();
        var hosts = EnforcementPlan.From([p]).Hosts;
        Assert.DoesNotContain("reddit.com", hosts);
        Assert.DoesNotContain("www.reddit.com", hosts);
        Assert.DoesNotContain("m.reddit.com", hosts);
        Assert.DoesNotContain("old.reddit.com", hosts);
        Assert.DoesNotContain("new.reddit.com", hosts);
        Assert.DoesNotContain("sh.reddit.com", hosts);
        Assert.False(p.Blocks("www.reddit.com/r/matlab"));
        Assert.True(p.Blocks("www.reddit.com/r/all"));

        var wwwOnly = new BlockProfile { Sites = ["reddit.com"], Exceptions = ["www.reddit.com/r/matlab"] }.Normalize();
        var wwwHosts = EnforcementPlan.From([wwwOnly]).Hosts;
        Assert.DoesNotContain("www.reddit.com", wwwHosts);
        Assert.Contains("m.reddit.com", wwwHosts);
        Assert.Contains("old.reddit.com", wwwHosts);
    }

    [Fact]
    public void SubdomainsAndPortsNormalizeAndExpandCleanly()
    {
        Assert.Equal("example.com/path", DomainNormalizer.Normalize("https://example.com:443/path"));
        Assert.Equal("example.com", DomainNormalizer.Normalize("example.com:8080"));
        Assert.Equal("www.reddit.com/r/all", DomainNormalizer.Normalize("http://www.reddit.com:443/r/all/"));
        Assert.Equal("amazon.com", DomainNormalizer.Suggest("https://www.amazon.com/gp/cart"));
        Assert.Equal("reddit.com", DomainNormalizer.Suggest("www.reddit.com"));
        Assert.Null(DomainNormalizer.Suggest("www.com"));

        var hosts = EnforcementPlan.From([new BlockProfile { Sites = ["reddit.com", "youtube.com", "telegram.org", "www.linkedin.com"] }]).Hosts;
        Assert.Contains("new.reddit.com", hosts);
        Assert.Contains("sh.reddit.com", hosts);
        Assert.Contains("music.youtube.com", hosts);
        Assert.Contains("studio.youtube.com", hosts);
        Assert.Contains("webk.telegram.org", hosts);
        Assert.Contains("webz.telegram.org", hosts);
        Assert.Contains("www.linkedin.com", hosts);
        Assert.DoesNotContain("www.www.linkedin.com", hosts);
        Assert.DoesNotContain("m.www.linkedin.com", hosts);
    }

    [Theory]
    [InlineData("a.com\r\n0.0.0.0 example.com")]
    [InlineData("localhost")]
    [InlineData("https://user@x.com")]
    [InlineData("*.com")]
    [InlineData("youtube.com/foo/..")]
    [InlineData("*")]
    [InlineData("x.com#foo")]
    [InlineData("example.com:0")]
    [InlineData("example.com:99999")]
    [InlineData("example.com:abc")]
    [InlineData("ftp://example.com")]
    [InlineData("javascript:alert(1)")]
    public void RejectMalformed(string name) => Assert.Throws<ArgumentException>(() => DomainNormalizer.Normalize(name));

    [Theory]
    [InlineData("")]
    [InlineData("# café\n127.0.0.1 example.org")]
    [InlineData("127.0.0.1 localhost\r\n")]
    public void FencedSectionIsReversible(string content)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(content);
        string[] rules = ["x.com", "youtube.com/shorts"];
        var written = HostsFileRewriter.Rewrite(bytes, rules);
        Assert.Equal(written, HostsFileRewriter.Rewrite(written, rules));
        Assert.Equal(bytes, HostsFileRewriter.Rewrite(written, []));
        Assert.DoesNotContain("youtube", System.Text.Encoding.UTF8.GetString(written));
    }

    [Theory]
    [InlineData("explorer.exe")]
    [InlineData("lsass.exe")]
    [InlineData("svchost.exe")]
    [InlineData("Chrome.exe")]
    [InlineData("firefox.exe")]
    [InlineData("taskmgr.exe")]
    public void ProtectedProcess(string name)
    {
        Assert.Throws<ArgumentException>(() => ProcessFingerprintMatcher.Validate(new(name)));
        Assert.False(ProcessFingerprintMatcher.Matches(new("Telegram.exe"), new(name, Original: "Telegram.exe")));
    }

    [Fact]
    public void DetectCopy()
    {
        AppRule r = new("Telegram.exe", Hash: "abc");
        Assert.True(ProcessFingerprintMatcher.Matches(r, new("totally_not_telegram.exe", Original: "Telegram.exe")));
        Assert.True(ProcessFingerprintMatcher.Matches(r, new("renamed.exe", Hash: "ABC")));
    }

    [Fact]
    public void OvernightScheduleRunsOnce()
    {
        var at = Now.Date.AddHours(23);
        state.Schedules.Add(new(Guid.NewGuid(), state.Profiles[0].Id, 1 << (int)at.DayOfWeek, 1320, 120, new()));
        LockTimerStateMachine.Advance(state, 0, "x", at.AddHours(2));
        Assert.Equal(3600, state.Sessions.Single().Remaining);
        LockTimerStateMachine.Advance(state, 3600000, "x", at.AddHours(2));
        Assert.Empty(state.Sessions);
    }

    [Fact]
    public void BudgetLocksUntilMidnight()
    {
        Guid id = state.Profiles[0].Id;
        Send(new(Op.SaveBudget, Budget: new(Guid.NewGuid(), id, 1)));
        Tick(0);
        LockTimerStateMachine.Advance(state, 60000, "boot", Now, new HashSet<Guid> { id });
        Assert.Equal(14 * 3600, state.Sessions.Single().Remaining);
    }

    [Fact]
    public void BudgetMinutesCanChangeWithoutResettingUse()
    {
        Guid id = state.Profiles[0].Id;
        var cap = new AllowanceBudget(Guid.NewGuid(), id, 10);
        Send(new(Op.SaveBudget, Budget: cap));
        Tick(0);
        LockTimerStateMachine.Advance(state, 60000, "boot", Now, new HashSet<Guid> { id });
        Assert.Equal(60, state.Budgets.Single().Used);
        Send(new(Op.SaveBudget, Budget: cap with { Minutes = 20 }));
        Assert.Equal(20, state.Budgets.Single().Minutes);
        Assert.Equal(60, state.Budgets.Single().Used);
        Assert.Single(state.Budgets);
    }
}
