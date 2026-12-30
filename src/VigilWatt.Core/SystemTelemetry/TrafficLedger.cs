using System.Collections.Immutable;
using Microsoft.Data.Sqlite;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 按本地日期汇总连续区间，持有写锁期间保存绝对值。
/// 2026/12/26 21:30:00 Codex
/// </summary>
public sealed class TrafficLedger(string path) : IDisposable
{
    public readonly record struct Total(long Rx, long Tx);
    public readonly record struct Bar(DateOnly Day, Total? Bytes, double Down, double Up);

    public static Bar[] Trend(IReadOnlyDictionary<DateOnly, Total> days, DateOnly today)
    {
        var dates = Enumerable.Range(-29, 30).Select(offset => today.AddDays(offset)).ToArray();
        double peak = Math.Max(1d, dates.Max(day =>
            days.TryGetValue(day, out var t) ? (double)t.Rx + t.Tx : 0d));
        return dates.Select(day => days.TryGetValue(day, out var t)
            ? new Bar(day, t, t.Rx / peak, t.Tx / peak)
            : new Bar(day, null, 0, 0)).ToArray();
    }

    private readonly Dictionary<(DateOnly Day, string Id), Total> _rows = new();
    private readonly HashSet<(DateOnly Day, string Id)> _dirty = new();
    private ImmutableDictionary<DateOnly, Total> _days = ImmutableDictionary<DateOnly, Total>.Empty;
    private ImmutableDictionary<(int Year, int Month), Total> _months = ImmutableDictionary<(int, int), Total>.Empty;
    public Total Lifetime { get; private set; }
    public IReadOnlyDictionary<(int Year, int Month), Total> Months => _months;
    private FileStream? _lease;
    private long _next;
    public DateTimeOffset? First { get; private set; }
    public DateTimeOffset? Last { get; private set; }
    public DateTimeOffset? LastGap { get; private set; }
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
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS coverage(id INTEGER PRIMARY KEY, start_ms INTEGER, end_ms INTEGER, gap_ms INTEGER)";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT start_ms,end_ms,gap_ms FROM coverage WHERE id=1";
            using (var state = cmd.ExecuteReader())
            {
                if (state.Read())
                {
                    First = DateTimeOffset.FromUnixTimeMilliseconds(state.GetInt64(0));
                    Last = DateTimeOffset.FromUnixTimeMilliseconds(state.GetInt64(1));
                    LastGap = state.IsDBNull(2) ? null : DateTimeOffset.FromUnixTimeMilliseconds(state.GetInt64(2));
                }
            }
            cmd.CommandText = "SELECT day,nic,rx,tx FROM daily";
            using var r = cmd.ExecuteReader();
            _rows.Clear();
            while (r.Read()) _rows.Add((DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                r.GetString(1)), new(r.GetInt64(2), r.GetInt64(3)));
            ResetTotals();
            foreach (var (key, value) in _rows) Accumulate(key.Day, value.Rx, value.Tx);
            _lease = lease;
        }
        catch { lease.Dispose(); throw; }
    }

    public void Add(DateTimeOffset end, SystemSampler.Transfer t)
    {
        Load();
        var day = DateOnly.FromDateTime(end.DateTime);
        var start = end.AddSeconds(-t.Seconds);
        First ??= start;
        if (Last != end)
        {
            if (Last is { } prior && Math.Abs((start - prior).TotalMilliseconds) > 100)
                LastGap = start;
            Last = end;
        }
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
            Accumulate(date, rx, tx);
            _rows[key] = new(checked(prior.Rx + rx), checked(prior.Tx + tx));
            _dirty.Add(key);
        }
    }

    public IReadOnlyDictionary<DateOnly, Total> Days() => _days;

    private void ResetTotals()
    {
        _days = _days.Clear();
        _months = _months.Clear();
        Lifetime = default;
    }

    private void Accumulate(DateOnly date, long rx, long tx)
    {
        Total Plus(Total t) => new(checked(t.Rx + rx), checked(t.Tx + tx));
        var month = (date.Year, date.Month);
        var dayTotal = Plus(_days.GetValueOrDefault(date));
        var monthTotal = Plus(_months.GetValueOrDefault(month));
        Lifetime = Plus(Lifetime);
        _days = _days.SetItem(date, dayTotal);
        _months = _months.SetItem(month, monthTotal);
    }

    public void Flush(bool force = true)
    {
        if (_dirty.Count == 0 || (!force && Environment.TickCount64 < _next)) return;
        _next = Environment.TickCount64 + 30000;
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
        using (var state = db.CreateCommand())
        {
            state.Transaction = tx;
            state.CommandText = "INSERT OR REPLACE INTO coverage VALUES(1,$start,$end,$gap)";
            state.Parameters.AddWithValue("$start", First!.Value.ToUnixTimeMilliseconds());
            state.Parameters.AddWithValue("$end", Last!.Value.ToUnixTimeMilliseconds());
            state.Parameters.AddWithValue("$gap", (object?)LastGap?.ToUnixTimeMilliseconds() ?? DBNull.Value);
            state.ExecuteNonQuery();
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
        using var tx = db.BeginTransaction();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM daily; DELETE FROM coverage";
        cmd.ExecuteNonQuery();
        tx.Commit();
        First = Last = LastGap = null;
        _dirty.Clear();
        _rows.Clear();
        ResetTotals();
        Unsaved = false;
        _next = default;
    }

    public void Dispose()
    {
        try { Flush(); }
        finally { _lease?.Dispose(); _lease = null; }
    }
}
