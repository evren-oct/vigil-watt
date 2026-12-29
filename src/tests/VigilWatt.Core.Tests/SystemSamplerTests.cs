using System;
using System.Collections.Generic;
using System.Linq;
using VigilWatt.Core.SystemTelemetry;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 核对系统遥测计算与计数器重置行为。
/// 2026/12/26 20:30:00 Codex
/// </summary>
public class SystemSamplerTests
{
    [Fact]
    public void KernelIncludesIdle()
    {
        Assert.Equal(40d, SystemSampler.Busy(60, 70, 30)!.Value);
        Assert.Null(SystemSampler.Busy(0, 0, 0));
        Assert.Null(SystemSampler.Busy(120, 70, 30));
    }

    [Fact]
    public void RatesUseElapsedTime()
    {
        var delta = SystemSampler.Delta("a", new(1, 1), new(6000001, 200001), 2)!.Value;
        var sample = new SystemSampler.Sample(default, null, 32, 8, [delta]);
        Assert.Equal(3000000d, sample.Download!.Value);
        Assert.Equal(100000d, sample.Upload!.Value);
        Assert.Equal(75d, sample.MemoryPercent!.Value);
        Assert.Null(SystemSampler.Delta("a", new(4, 5), new(3, 6), 1));
        Assert.Null(SystemSampler.Delta("a", default, default, 0));
    }

    [Fact]
    public void WindowsCounters_CanReadExplicitInterfaceWithoutAssumingPhysicalNic()
    {
        var ids = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
            .Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sampler = new SystemSampler();
        var first = sampler.Read(TimeSpan.FromSeconds(1), true, true, true, ids);
        Assert.Empty(first.Transfers);
        Assert.InRange(first.MemoryPercent!.Value, 0d, 100d);
        var next = sampler.Read(TimeSpan.FromSeconds(1), true, true, true, ids);
        if (ids.Count > 0) Assert.NotEmpty(next.Transfers);
        Assert.All(next.Transfers, t => Assert.Contains(t.Id, ids));
    }

    private sealed class Clock : TimeProvider
    {
        public int Seconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Seconds * 1000L;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void ForegroundUsesPreviousIntervalThenResetsAfterSleep()
    {
        var clock = new Clock();
        var sampler = new SystemSampler(clock, _ => [("A", "A", new SystemSampler.Counter((ulong)clock.Seconds * 10, 0))]);
        SystemSampler.Sample Read(int period) => sampler.Read(TimeSpan.FromSeconds(period), true, false, false);
        Assert.Empty(Read(5).Transfers);
        clock.Seconds = 4;
        Assert.Equal(40L, Assert.Single(Read(1).Transfers).Received);
        clock.Seconds = 5;
        Assert.Equal(10L, Assert.Single(Read(5).Transfers).Received);
        clock.Seconds = 25;
        Assert.Empty(Read(1).Transfers);
        clock.Seconds++;
        Assert.Equal(10d, Read(1).Download!.Value);
    }

    [Fact]
    public void FailedEnumerationDoesNotAdvanceTimeOrCommitPartialCounters()
    {
        var clock = new Clock();
        IEnumerable<(string, string, SystemSampler.Counter)> Source(IReadOnlySet<string>? selection)
        {
            yield return ("A", "A", new((ulong)clock.Seconds * 10, 0));
            if (clock.Seconds == 1) throw new IOException();
        }
        var sampler = new SystemSampler(clock, Source);
        SystemSampler.Sample Read() => sampler.Read(TimeSpan.FromSeconds(1), true, false, false);
        Read();
        clock.Seconds++;
        Assert.Throws<IOException>(() => { Read(); });
        clock.Seconds++;
        var recovered = Read();
        Assert.Equal(20L, Assert.Single(recovered.Transfers).Received);
        Assert.Equal(10d, recovered.Download!.Value);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(5000)]
    public void StaleAfterThreePeriods(int interval)
    {
        Assert.True(SystemSampler.Fresh(3 * interval - 1, 0, interval));
        Assert.False(SystemSampler.Fresh(3 * interval, 0, interval));
        Assert.False(SystemSampler.Fresh(1, 2, interval));
    }
}
