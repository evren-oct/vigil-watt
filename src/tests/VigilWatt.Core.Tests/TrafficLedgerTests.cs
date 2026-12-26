using VigilWatt.Core.SystemTelemetry;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 核对午夜分摊、多接口合计、锁和重复保存。
/// 2026/12/26 21:35:00 Codex
/// </summary>
public class TrafficLedgerTests
{
    [Fact]
    public void Trend_UsesCalendarDaysAndOnlyVisibleTotalsForScale()
    {
        var end = new DateOnly(2026, 1, 2);
        var days = new Dictionary<DateOnly, TrafficLedger.Total>
        {
            [end.AddDays(-30)] = new(1000, 2000),
            [end.AddDays(-29)] = new(3, 1),
            [end.AddDays(-2)] = new(0, 0),
            [end] = new(1, 1),
            [end.AddDays(1)] = new(999, 0)
        };
        var bars = TrafficLedger.Trend(days, end);
        Assert.Equal(30, bars.Length);
        Assert.Equal(end.AddDays(-29), bars[0].Day);
        Assert.Equal(.75, bars[0].Down);
        Assert.Equal(.25, bars[0].Up);
        Assert.True(bars[^3].Bytes.HasValue);
        Assert.Null(bars[^2].Bytes);
        Assert.Equal(end, bars[^1].Day);
        Assert.Equal(.5, bars[^1].Down + bars[^1].Up);
        days.Clear();
        Assert.All(TrafficLedger.Trend(days, end), bar =>
        {
            Assert.Null(bar.Bytes);
            Assert.Equal(0d, bar.Down + bar.Up);
        });
    }

    [Fact]
    public void ExitTwice_FlushesPendingOnce()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var now = DateTimeOffset.UtcNow;
        try
        {
            var ledger = new TrafficLedger(path);
            ledger.Add(now, new("A", 20, 10, 1));
            ledger.Flush();
            ledger.Add(now.AddSeconds(1), new("A", 40, 12, 1));
            ledger.Dispose();
            ledger.Dispose();
            using var reopened = new TrafficLedger(path);
            reopened.Load();
            Assert.Equal(60L, reopened.Days().Values.Sum(x => x.Rx));
            Assert.Equal(22L, reopened.Days().Values.Sum(x => x.Tx));
        }
        finally { File.Delete(path); File.Delete(path + ".lock"); }
    }

    [Fact]
    public void Midnight_Restart_PreservesBytes()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var end = new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.FromHours(8));
        try
        {
            using (var ledger = new TrafficLedger(path))
            {
                ledger.Add(end, new("A", 11, 5, 2));
                ledger.Flush();
                ledger.Add(end, new("B", 2, 4, 1));
                ledger.Flush();
                ledger.Flush();
                using var other = new TrafficLedger(path);
                Assert.Throws<IOException>(() => other.Load());
            }
            using var reopened = new TrafficLedger(path);
            reopened.Load();
            var days = reopened.Days();
            Assert.Equal(new TrafficLedger.Total(5, 2), days[new(2025, 12, 31)]);
            Assert.Equal(new TrafficLedger.Total(8, 7), days[new(2026, 1, 1)]);
            Assert.Equal(end.AddSeconds(-2), reopened.First);
            reopened.Add(end.AddSeconds(20), new("B", 4, 8, 2));
            Assert.Equal(end.AddSeconds(18), reopened.LastGap);
            reopened.Clear();
            reopened.Flush();
            Assert.Empty(reopened.Days());
            Assert.Null(reopened.First);
        }
        finally { File.Delete(path); File.Delete(path + ".lock"); }
    }
}
