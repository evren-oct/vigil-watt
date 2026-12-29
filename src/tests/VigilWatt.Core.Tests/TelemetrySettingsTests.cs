using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证旧设置与开启条件、贴片顺序及子项依赖。
/// 2026/12/26 21:50:00 Codex
/// </summary>
public class TelemetrySettingsTests
{
    [Fact]
    public void Disabled_IsInertAndKeepsBatteryIndependent()
    {
        var settings = new AppSettings { MonitorItems = -1, TaskbarBatteryEnabled = false };
        Assert.False(settings.ShowTaskbarPill);
        Assert.Equal(0, settings.ActiveMetrics);
        settings.TaskbarBatteryEnabled = true;
        Assert.True(settings.ShowTaskbarPill);
        settings.TaskbarBatteryEnabled = false;
        settings.SystemMonitorEnabled = true;
        Assert.Equal(31, settings.ActiveMetrics);
        settings.RecordTraffic = true;
        Assert.Equal(63, settings.ActiveMetrics);
        settings.SensorsEnabled = true;
        Assert.Equal(1023, settings.ActiveMetrics);
        settings.PillOrder = [8, -1, 8, 3, 55];
        Assert.Equal(new[] { 8, 3, 0, 1, 2, 4, 5, 6, 7, 9 }, settings.OrderedMetrics().ToArray());
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(111, 0)]
    [InlineData(112, 1)]
    [InlineData(187, 1)]
    [InlineData(188, 2)]
    public void MixedPillRespectsRemainingRoom(int room, int visible) =>
        Assert.Equal(visible, AppSettings.VisibleMetricCount(room, [112, 76]));
}
