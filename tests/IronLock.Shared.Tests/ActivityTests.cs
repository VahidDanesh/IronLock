using IronLock.Tracking;

namespace IronLock.Shared.Tests;

public sealed class ActivityTests
{
    private static readonly DateTimeOffset Origin=new(2026,12,23,10,0,0,TimeSpan.FromHours(3.5));
    private static Moment At(long ms)=>new(Origin.AddMilliseconds(ms),5000+ms,"boot-1");

    [Fact]
    public void FocusAndBreakSwitchAtOneInstant()
    {
        using var store=new ActivityStore(":memory:");
        var first=store.Switch(TimerAction.StartFocus,null,At(0));
        Assert.Equal(2700000,first.Focus!.Elapsed(At(2700000)));
        var pause=store.Switch(TimerAction.StopFocus,first.Active!.Id,At(2700000));
        Assert.Equal(TimerKind.Break,pause.Active!.Kind);
        Assert.Equal(pause.Focus!.Stop,pause.Break!.Start.Local);
        Assert.Equal(2700000,pause.Focus.DurationMs);
        var resume=store.Switch(TimerAction.StartFocus,pause.Break.Id,At(3000000));
        Assert.Equal(TimerKind.Focus,resume.Active!.Kind);
        Assert.Equal(resume.Break!.Stop,resume.Focus!.Start.Local);
        Assert.Equal(300000,resume.Break.DurationMs);
        Assert.Equal(3,resume.Rows.Length);
        Assert.Single(resume.Rows,s=>s.Stop==null);
        var manual=store.Switch(TimerAction.StartBreak,resume.Active.Id,At(3010000));
        var idle=store.Switch(TimerAction.StopBreak,manual.Active!.Id,At(3020000));
        Assert.Null(idle.Active);
        Assert.Equal(4,idle.Rows.Length);
        Assert.Equal(3020000,idle.Rows.Sum(x=>x.DurationMs));
    }

    [Fact]
    public void RejectsStaleAndDuplicateClicksWithoutEditingHistory()
    {
        using var store=new ActivityStore(":memory:");
        var active=store.Switch(TimerAction.StartFocus,null,At(0)).Active!;
        Assert.Throws<InvalidOperationException>(()=>store.Switch(TimerAction.StartFocus,null,At(100)));
        Assert.Throws<InvalidOperationException>(()=>store.Switch(TimerAction.StopBreak,active.Id,At(200)));
        Assert.Equal(active,Assert.Single(store.Timers().Rows));
    }

    [Fact]
    public void ElapsedIsMonotonicAndFallsBackToWallTimeAcrossBoots()
    {
        var running=new TimerSession(1,TimerKind.Focus,At(0),null,null);
        Assert.Equal(1234,running.Elapsed(At(1234) with {Local=Origin.AddHours(-2)}));
        Assert.Equal(7200000,running.Elapsed(At(1000) with {Local=Origin.AddHours(2),Boot="boot-2"}));
        Assert.Equal(0,running.Elapsed(At(1000) with {Local=Origin.AddHours(-2),Boot=""}));
    }

    [Fact]
    public void HistoryPaginationDoesNotChangeActiveTimer()
    {
        using var store=new ActivityStore(":memory:");
        TimerSession? active=null;
        for(int i=0;i<=ActivityStore.PageSize;i++)
            active=store.Switch(i%2==0?TimerAction.StartFocus:TimerAction.StopFocus,active?.Id,At(i*1000)).Active;
        Assert.True(store.Timers().More);
        var old=store.Timers(1);
        Assert.False(old.More);
        Assert.Equal(1,Assert.Single(old.Rows).Id);
        Assert.Equal(active,old.Active);
    }

    [Fact]
    public void RestartPreservesRunningTimer()
    {
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var store=new ActivityStore(path))
                store.Switch(TimerAction.StartFocus,null,At(0));
            using var next=new ActivityStore(path);
            Assert.Equal(61000,next.Timers().Active!.Elapsed(At(61000)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OpeningAnOlderDatabaseRemovesUsageHistory()
    {
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try
        {
            using(var setup=new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
            {
                setup.Open();
                using var cmd=setup.CreateCommand();
                cmd.CommandText="""
                    CREATE TABLE daily_usage (day INTEGER NOT NULL, kind INTEGER NOT NULL, name TEXT NOT NULL, ms INTEGER NOT NULL, PRIMARY KEY(day,kind,name));
                    INSERT INTO daily_usage VALUES(1,0,'chrome.exe',1000);
                    CREATE TABLE preferences (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
                    INSERT INTO preferences VALUES('track_usage',1);
                    """;
                cmd.ExecuteNonQuery();
            }
            using (var store=new ActivityStore(path))
            {
                store.Switch(TimerAction.StartFocus,null,At(0));
                Assert.NotNull(store.Timers().Active);
            }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path); File.Delete(path+"-wal"); File.Delete(path+"-shm");
        }
    }
}
