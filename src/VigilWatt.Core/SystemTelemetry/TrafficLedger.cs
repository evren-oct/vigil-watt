using Microsoft.Data.Sqlite;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 按本地日期汇总连续区间，持有写锁期间保存绝对值。
/// 2026/12/26 21:30:00 Codex
/// </summary>
public sealed class TrafficLedger(string path) : IDisposable
{
    public readonly record struct Total(long Rx, long Tx);
    private readonly Dictionary<(DateOnly Day, string Id), Total> _rows = new();
    private readonly HashSet<(DateOnly Day, string Id)> _dirty = new();
    private FileStream? _lease;
    private DateTimeOffset _next;
    public bool Unsaved { get; private set; }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, DefaultTimeout = 1, Pooling = false }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    public void Load()
    {
        if (_lease != null) return;
        var lease = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS daily(day TEXT, nic TEXT, rx INTEGER, tx INTEGER, PRIMARY KEY(day,nic))";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT day,nic,rx,tx FROM daily";
            using var r = cmd.ExecuteReader();
            _rows.Clear();
            while (r.Read()) _rows.Add((DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                r.GetString(1)), new(r.GetInt64(2), r.GetInt64(3)));
            _lease = lease;
        }
        catch { lease.Dispose(); throw; }
    }

    public void Add(DateTimeOffset end, SystemSampler.Transfer t)
    {
        Load();
        var day = DateOnly.FromDateTime(end.DateTime);
        var start = end.AddSeconds(-t.Seconds);
        if (start.Date != end.Date)
        {
            var fraction = (decimal)(end.Date - start.DateTime).Ticks / (end - start).Ticks;
            long rx = (long)(t.Received * fraction), tx = (long)(t.Sent * fraction);
            Increase(day.AddDays(-1), rx, tx);
            Increase(day, t.Received - rx, t.Sent - tx);
            _next = default;
        }
        else Increase(day, t.Received, t.Sent);

        void Increase(DateOnly date, long rx, long tx)
        {
            var key = (date, t.Id);
            var prior = _rows.GetValueOrDefault(key);
            _rows[key] = new(checked(prior.Rx + rx), checked(prior.Tx + tx));
            _dirty.Add(key);
        }
    }

    public Dictionary<DateOnly, Total> Days() => _rows.GroupBy(x => x.Key.Day)
        .ToDictionary(g => g.Key, g => new Total(g.Sum(x => x.Value.Rx), g.Sum(x => x.Value.Tx)));

    public void Flush(bool force = true)
    {
        if (_dirty.Count == 0 || (!force && DateTimeOffset.UtcNow < _next)) return;
        _next = DateTimeOffset.UtcNow.AddSeconds(30);
        Unsaved = true;
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (var key in _dirty)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO daily VALUES ($day,$nic,$rx,$tx)";
            cmd.Parameters.AddWithValue("$day", key.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("$nic", key.Id);
            cmd.Parameters.AddWithValue("$rx", _rows[key].Rx);
            cmd.Parameters.AddWithValue("$tx", _rows[key].Tx);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        _dirty.Clear();
        Unsaved = false;
    }

    public void Clear()
    {
        Load();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM daily";
        cmd.ExecuteNonQuery();
        _dirty.Clear();
        _rows.Clear();
        Unsaved = false;
        _next = default;
    }

    public void Dispose()
    {
        try { Flush(); }
        finally { _lease?.Dispose(); _lease = null; }
    }
}
