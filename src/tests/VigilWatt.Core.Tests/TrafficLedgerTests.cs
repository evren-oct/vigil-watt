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
