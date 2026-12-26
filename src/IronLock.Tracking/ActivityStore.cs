using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace IronLock.Tracking;

// This connection belongs to the interactive desktop user. Nothing here opens
// the enforcement database or sends commands to the Windows service.
public sealed partial class ActivityStore : IDisposable
{
    private readonly object gate = new();
    private readonly SqliteConnection db;
    private TimerHistory completed = TimerHistory.Empty;
    private long lastCompleted;
    private bool disposed;
    public const int PageSize = 12;

    public ActivityStore(string path)
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource=path, Pooling=false, DefaultTimeout=2
        }.ToString());
        try
        {
            db.Open();
            using var setup=Command("""
                PRAGMA journal_mode=WAL;
                PRAGMA synchronous=NORMAL;
                CREATE TABLE IF NOT EXISTS timer_sessions (
                    id INTEGER PRIMARY KEY, kind INTEGER NOT NULL,
                    started TEXT NOT NULL, tick INTEGER NOT NULL, boot TEXT NOT NULL,
                    stopped TEXT, elapsed INTEGER);
                CREATE UNIQUE INDEX IF NOT EXISTS one_active ON timer_sessions((1)) WHERE stopped IS NULL;
                CREATE INDEX IF NOT EXISTS by_timer ON timer_sessions(kind,id);
                CREATE TABLE IF NOT EXISTS focus_lock_days (day INTEGER PRIMARY KEY);
                CREATE TABLE IF NOT EXISTS preferences (name TEXT PRIMARY KEY, value INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS timer_categories (
                    id INTEGER PRIMARY KEY, name TEXT NOT NULL, name_key TEXT NOT NULL UNIQUE);
                CREATE TABLE IF NOT EXISTS timer_session_categories (
                    session_id INTEGER PRIMARY KEY, category_id INTEGER NOT NULL, prior_focus_ms INTEGER NOT NULL);
                DROP TABLE IF EXISTS daily_usage;
                DELETE FROM preferences WHERE name='track_usage';
                """);
            setup.ExecuteNonQuery();
            LoadReminders();
        }
        catch { db.Dispose(); throw; }
    }

    private SqliteCommand Command(string sql, SqliteTransaction? tx=null)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var command=db.CreateCommand();
        command.CommandText=sql;
        command.Transaction=tx;
        return command;
    }

    private static TimerSession Read(SqliteDataReader row)
    {
        static DateTimeOffset Stamp(string text) => DateTimeOffset.ParseExact(text,"O",CultureInfo.InvariantCulture);
        return new(row.GetInt64(0),(TimerKind)row.GetInt32(1),
            new(Stamp(row.GetString(2)),row.GetInt64(3),row.GetString(4)),
            row.IsDBNull(5)?null:Stamp(row.GetString(5)),row.IsDBNull(6)?null:row.GetInt64(6));
    }

    private TimerSession? Latest(TimerKind? kind, SqliteTransaction? tx=null)
    {
        using var cmd=Command(TaggedSessions+(kind==null
            ? " WHERE stopped IS NULL"
            : " WHERE kind=$kind ORDER BY t.id DESC LIMIT 1"),tx);
        if (kind!=null) cmd.Parameters.AddWithValue("$kind",(int)kind);
        using var reader=cmd.ExecuteReader();
        return reader.Read() ? ReadTagged(reader) : null;
    }

    public TimerReport Timers(int page=0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        lock(gate)
        {
            // Sessions are appended in order, and only the newest row can be
            // open. Replay the existing log once, then only newly stopped rows.
            using (var history=Command(TaggedSessions+" WHERE t.id > $after AND stopped IS NOT NULL ORDER BY t.id"))
            {
                history.Parameters.AddWithValue("$after",lastCompleted);
                using var entries=history.ExecuteReader();
                while(entries.Read())
                {
                    var entry=ReadTagged(entries);
                    var bucket=categoryTotals.GetValueOrDefault(entry.CategoryId,TimerHistory.Empty);
                    categoryTotals=categoryTotals.SetItem(entry.CategoryId,
                        bucket.Add(entry.Kind,entry.Start.Local,entry.Stop!.Value,entry.DurationMs!.Value));
                    completed=completed.Add(entry.Kind,entry.Start.Local,entry.Stop!.Value,entry.DurationMs!.Value);
                    lastCompleted=entry.Id;
                }
            }
            List<TimerSession> rows=[];
            using var cmd=Command(TaggedSessions+" ORDER BY t.id DESC LIMIT $size OFFSET $skip");
            cmd.Parameters.AddWithValue("$size",PageSize+1);
            cmd.Parameters.AddWithValue("$skip",(long)page*PageSize);
            using (var result=cmd.ExecuteReader())
                while(result.Read()) rows.Add(ReadTagged(result));
            return new(Latest(TimerKind.Focus),Latest(TimerKind.Break),rows.Take(PageSize).ToArray(),rows.Count>PageSize)
                { Completed=completed, Reminder=reminder, Categories=ReadCategories(),
                  SelectedCategoryId=SelectedCategory(), CategoryTotals=categoryTotals };
        }
    }

    public TimerReport Switch(TimerAction action, long? expectedActiveId, Moment now)
    {
        lock(gate)
        {
            using var tx=db.BeginTransaction();
            var active=Latest(null,tx);
            if (active?.Id!=expectedActiveId)
                throw new InvalidOperationException("The timer changed. Refresh and try again.");
            var next=TimerSession.Next(active?.Kind,action);
            if (active!=null) StopSession(active,now,tx);
            if (next!=null) StartSession(next.Value,now,SelectedCategory(tx),0,tx);
            tx.Commit();
            reminderFocus=null;
            lastInterval=0;
            var report=Timers();
            if(next==TimerKind.Focus)reminderFocus=report.Active;
            return report;
        }
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed)return;
            disposed=true;
            db.Dispose();
        }
    }
}
