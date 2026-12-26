namespace IronLock.App;

// Timer storage stays on a background task. IronLock does not sample or record
// the apps or websites you use.
internal sealed class ActivityTracker : IDisposable
{
    private readonly Task<ActivityStore> store;
    private volatile string boot="";
    public string Boot { set => boot=value; }
    public Moment Now => Moment.Now(boot);
    public long? PollReminder() => store.IsCompletedSuccessfully ? store.Result.PollReminder(Now) : null;
    private bool checkingOverlap;
    private DateOnly? recovered;
    private bool wasLocked;
    public LockHistory? LockTimes { get; private set; }
    public void SetLockTimes(IReadOnlyDictionary<DateOnly,FocusStats>? stats,IReadOnlySet<DateOnly>? matches=null)
    {
        if(stats==null) { LockTimes=null; recovered=null; return; }
        if(LockTimes is {} previous && previous.Milliseconds.Count==stats.Count &&
            (matches==null || matches==previous.OverlapDays) &&
            stats.All(pair=>previous.Milliseconds.TryGetValue(pair.Key,out long ms) && ms==pair.Value.Seconds*1000L))
            return;
        LockTimes=new(stats.ToDictionary(pair=>pair.Key,pair=>pair.Value.Seconds*1000L),
            matches??LockTimes?.OverlapDays??new HashSet<DateOnly>());
    }

    // Observe the existing status heartbeat. Never delay lock commands for SQLite.
    public async Task ObserveLocks(State snapshot)
    {
        SetLockTimes(snapshot.Stats);
        var locks=LockTimes!;
        var day=DateOnly.FromDateTime(snapshot.Checkpoint);
        bool active=snapshot.Sessions.Any(s=>!s.ActivePass && s.Remaining>0);
        bool recover=recovered!=day || (wasLocked && !active && !locks.OverlapDays.Contains(day));
        if(checkingOverlap || (!recover && (!active || locks.OverlapDays.Contains(day))))return;
        wasLocked=active;
        checkingOverlap=true;
        try
        {
            var matches=await Read(db=>db.OverlapDays(snapshot.Checkpoint,active,locks.Milliseconds,
                recover ? PastLocks(snapshot) : null));
            if(LockTimes is not {} current)return;
            recovered=day;
            if(current.OverlapDays!=matches)LockTimes=current with {OverlapDays=matches};
        }
        catch(Exception) { /* Keep lock control and the raw daily totals available. */ }
        finally { checkingOverlap=false; }
    }

    private static IEnumerable<LockWindow> PastLocks(State snapshot)
    {
        var events=new List<(DateTime When,bool Started)>();
        foreach(var entry in snapshot.History)
        {
            var text=entry.Description;
            if(text.Contains(" items · ",StringComparison.Ordinal))continue;
            if(text.EndsWith(" · Standard lock started",StringComparison.Ordinal) ||
                text.EndsWith(" · Heavy lock started",StringComparison.Ordinal) ||
                text.EndsWith(" · Frozen lock started",StringComparison.Ordinal))events.Add((entry.When,true));
            else if(text.EndsWith(" pass minutes used",StringComparison.Ordinal) &&
                text.Contains(" · Lock ended · ",StringComparison.Ordinal))events.Add((entry.When,false));
        }
        var windows=LockWindow.Reconstruct(snapshot.Checkpoint,snapshot.Sessions.Count,events);
        return snapshot.History.Count<250 ? windows :
            windows.Where(w=>w.Start.Date>snapshot.History[^1].When.Date);
    }

    public ActivityTracker(bool local)
    {
        store=Task.Run(()=>
        {
            if(local) return new ActivityStore(":memory:");
            var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IronLock");
            Directory.CreateDirectory(root);
            return new ActivityStore(Path.Combine(root,"activity.db"));
        });
    }

    public async Task<T> Read<T>(Func<ActivityStore,T> operation)
    {
        var db=await store.ConfigureAwait(false);
        return await Task.Run(()=>operation(db)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        static void Close(Task<ActivityStore> task)
        {
            try { if(task.IsCompletedSuccessfully) task.Result.Dispose(); }
            catch(Exception) { /* A local storage failure must not block desktop shutdown. */ }
        }
        if(store.IsCompleted)Close(store);
        else _=store.ContinueWith(Close,TaskScheduler.Default);
    }
}
