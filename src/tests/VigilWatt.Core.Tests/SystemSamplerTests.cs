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
}
