using System.Text.Json;
using VigilWatt.Core.SystemTelemetry;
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
        Assert.Equal(new[] { 8, 3, 1, 0, 2, 4, 5, 6, 7, 9 }, settings.OrderedMetrics().ToArray());
    }

    [Fact]
    public void UploadPrecedesDownloadUnlessExplicitlyReordered()
    {
        var settings = new AppSettings();
        Assert.Equal(new[] { 1, 0 }, settings.OrderedMetrics().Take(2).ToArray());
        settings.PillOrder = [0, 1];
        Assert.Equal(new[] { 0, 1 }, settings.OrderedMetrics().Take(2).ToArray());
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(111, 0)]
    [InlineData(112, 1)]
    [InlineData(187, 1)]
    [InlineData(188, 2)]
    public void MixedPillRespectsRemainingRoom(int room, int visible) =>
        Assert.Equal(visible, AppSettings.VisibleMetricCount(room, [112, 76]));

    [Theory]
    [InlineData(false, false, 0, false)]
    [InlineData(true, false, 0, true)]
    [InlineData(false, true, 3, true)]
    [InlineData(true, true, 3, true)]
    [InlineData(false, false, 3, false)]
    [InlineData(false, true, 992, false)]
    public void LegacyPillFreezesEffectiveState(bool battery, bool monitor, int mask, bool expected)
    {
        string original = JsonSerializer.Serialize(new
        {
            TaskbarBatteryEnabled = battery, SystemMonitorEnabled = monitor, MonitorItems = mask,
            PillOrder = new[] { 1, 0 }, FutureSetting = 17
        });
        var settings = JsonSerializer.Deserialize<AppSettings>(original)!;
        Assert.Equal(expected, settings.PillRequested);
        Assert.Equal(expected, settings.ShowTaskbarPill);
        settings.SystemMonitorEnabled = !monitor;
        var saved = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.Equal(expected, saved.PillRequested);
        Assert.Equal(mask, saved.MonitorItems);
        Assert.Equal(new[] { 1, 0 }, saved.PillOrder);
        Assert.Equal(17, saved.ExtensionData!["FutureSetting"].GetInt32());
    }

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(false, false, true, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(false, true, true, 0)]
    [InlineData(true, false, false, 0)]
    [InlineData(true, false, true, 4)]
    [InlineData(true, true, false, 3)]
    [InlineData(true, true, true, 7)]
    public void SurfacesShareDemandAndRetainSelections(bool monitor, bool pill, bool island, int demand)
    {
        var settings = new AppSettings
        {
            SystemMonitorEnabled = monitor, PillEnabled = pill, TaskbarBatteryEnabled = true, MonitorItems = 3,
            Island = new IslandOptions { Enabled = island, Components = ["cpu"] }
        };
        Assert.Equal(pill, settings.ShowTaskbarPill);
        Assert.Equal(demand, IslandDemand.Combine(settings, false, IslandDemand.Capsule(settings.Island)));
        Assert.Equal(3, settings.MonitorItems);
    }

    [Fact]
    public void FailedPatchCannotPublishSamplingOrOverwriteUnrelatedFields()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(file, """{"Future":42,"Island":{"Preferred":"mouse","Future":11}}""");
            var live = new AppSettings();
            Assert.True(live.TryPatchAt(file, s => s.MonitorItems = 3));
            using var saved = JsonDocument.Parse(File.ReadAllText(file));
            Assert.Equal(42, saved.RootElement.GetProperty("Future").GetInt32());
            var island = saved.RootElement.GetProperty("Island");
            Assert.Equal("mouse", island.GetProperty("Preferred").GetString());
            Assert.Equal(11, island.GetProperty("Future").GetInt32());
            var original = File.ReadAllText(file);
            Directory.CreateDirectory(file + ".tmp");
            Assert.False(live.TryPatchAt(file, s => s.SystemMonitorEnabled = true));
            Assert.False(live.SystemMonitorEnabled);
            Assert.Equal(original, File.ReadAllText(file));
            Assert.Equal(3, live.MonitorItems);
        }
        finally { folder.Delete(true); }
    }
}
