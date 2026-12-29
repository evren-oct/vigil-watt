using System.Text.Json;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Notifications;
using VigilWatt.Core.Settings;
using VigilWatt.Core.SystemTelemetry;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 回归桌面岛的身份、投递、更新许可、设置和共享采样边界。
/// 2026/12/29 23:38:20 agent
/// </summary>
public sealed class IslandTests
{
    private static DeviceStatus Signal() => new()
    {
        Name = "同名", Id = "a", Source = DeviceSource.Hid24G, BatteryPercent = 10,
        SessionId = 2, BodyGeneration = 3, BatterySample = 4
    };

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(null, 20, false)]
    [InlineData(20, 20, true)]
    [InlineData(21, 20, false)]
    [InlineData(0, 0, false)]
    [InlineData(-1, 20, false)]
    [InlineData(15, 81, false)]
    public void RevalidateCurrentReading(int? percent, int threshold, bool expected)
    {
        var signal = Signal();
        var now = signal.Clone();
        now.BatteryPercent = percent;
        Assert.Equal(expected, NotificationPolicy.StillLow(signal, now, threshold, false));
    }

    [Fact]
    public void SuppressAfterIdentityOrStateChanges()
    {
        var signal = Signal();
        Assert.False(NotificationPolicy.StillLow(signal, null, 20, false));
        Assert.False(NotificationPolicy.StillLow(signal, signal, 20, true));
        Action<DeviceStatus>[] changes =
        [
            d => d.SessionId++, d => d.BodyGeneration++, d => d.BatterySample--,
            d => d.IsOnline = false, d => d.Charging = ChargingState.Full,
            d => d.Charging = ChargingState.Charging, d => d.Reported = new ReportedIdentity(1, 2, null)
        ];
        foreach (var change in changes)
        {
            var current = signal.Clone();
            change(current);
            Assert.False(NotificationPolicy.StillLow(signal, current, 20, false));
        }
    }

    [Fact]
    public void HoverAndFocusPreserveRemainingTime()
    {
        var clock = new NotificationClock();
        clock.Start(1000, 8);
        clock.Pause(3500);
        clock.Pause(12000);
        Assert.Equal(5500, clock.Remaining(15000));
        clock.Resume(20000);
        clock.Resume(20500);
        Assert.Equal(1, clock.Remaining(25499));
        Assert.Equal(0, clock.Remaining(25500));
    }

    [Theory]
    [InlineData(0, false, true, true, Delivery.Island)]
    [InlineData(0, false, false, true, Delivery.Prompt)]
    [InlineData(0, false, false, false, Delivery.System)]
    [InlineData(0, true, true, false, Delivery.Wait)]
    [InlineData(1, false, true, true, Delivery.System)]
    [InlineData(2, true, true, true, Delivery.Manual)]
    public void ChooseOneChannel(int channel, bool quiet, bool visible, bool foreground, Delivery expected) =>
        Assert.Equal(expected, NotificationDelivery.Update(channel, quiet, visible, foreground));

    [Fact]
    public void ImportantUpdateAndFullscreenForceLowToSystem()
    {
        Assert.Equal(Delivery.Island, NotificationDelivery.Battery(false, false, true, false));
        Assert.Equal(Delivery.System, NotificationDelivery.Battery(false, true, true, false));
        Assert.Equal(Delivery.System, NotificationDelivery.Battery(false, false, true, true));
        Assert.Equal(Delivery.System, NotificationDelivery.Battery(true, false, true, false));
    }

    [Fact]
    public void RetryRequiresFreshConfirmation()
    {
        var gate = new UpdateConfirmation();
        Assert.False(gate.Consume(0, true));
        long old = gate.Begin();
        gate.Cancel();
        Assert.False(gate.Consume(old, true));
        long current = gate.Begin();
        Assert.False(gate.Consume(old, true));
        Assert.False(gate.Consume(current, false));
        Assert.True(gate.Consume(current, true));
        Assert.False(gate.Consume(current, true));
    }

    [Fact]
    public void OldAndNewSettingsRoundTrip()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("""{"LowBatteryThreshold":13}""")!;
        Assert.False(old.Island.Enabled);
        Assert.Equal(13, old.LowBatteryThreshold);
        Assert.Equal(8, old.Island.Seconds);
        var current = JsonSerializer.Deserialize<AppSettings>("""
            {"Island":{"Enabled":true,"Components":["memory","device","device","invalid"],
            "Opacity":15,"Scale":500,"Seconds":17,"Future":42}}
            """)!;
        Assert.Equal(new[] { "memory", "device" }, current.Island.Components);
        Assert.Equal(72, current.Island.Opacity);
        Assert.Equal(125, current.Island.Scale);
        Assert.Equal(8, current.Island.Seconds);
        Assert.Contains("\"Future\":42", JsonSerializer.Serialize(current.Island));
    }

    [Fact]
    public void SharedDemandDoesNotRewritePillOrRequestUnauthorizedSensors()
    {
        var settings = new AppSettings { MonitorItems = 4 };
        var island = new IslandOptions { Enabled = true, Components = ["gpu", "network"] };
        Assert.Equal(19, IslandDemand.Capsule(island));
        Assert.Equal(0, IslandDemand.Capsule(island with { Mini = true }));
        Assert.Equal(0, IslandDemand.Combine(settings, true, 1023));
        settings.SystemMonitorEnabled = true;
        Assert.Equal(23, IslandDemand.Combine(settings, false, 19));
        Assert.Equal(31, IslandDemand.Combine(settings, false, 1023));
        settings.SensorsEnabled = settings.RecordTraffic = true;
        Assert.Equal(1023, IslandDemand.Combine(settings, true, 0));
        Assert.Equal(4, IslandDemand.Combine(settings, false, 0));
        Assert.Equal(4, settings.ActiveMetrics);
    }

    [Fact]
    public void PositionHandlesNegativeOriginsDpiAndShortScreens()
    {
        Assert.Equal((-1308, -76, 696, 300), IslandLayout.Place(-1920, -100, 1920, 1040, 1.5, 464, 200));
        Assert.Equal((24, 70, 320, 180), IslandLayout.Place(24, 70, 320, 180, 2, 464, 500));
    }

    [Fact]
    public void HoverExitHonorsPinAndKeyboard()
    {
        Assert.Equal(330, IslandLayout.PointerDelay(true, true, true, false, false));
        Assert.Equal(0, IslandLayout.PointerDelay(true, false, true, false, false));
        Assert.Equal(400, IslandLayout.PointerDelay(false, true, false, false, false));
        Assert.Equal(0, IslandLayout.PointerDelay(false, true, false, true, false));
        Assert.Equal(0, IslandLayout.PointerDelay(false, true, false, false, true));
    }

    [Fact]
    public void SavingIslandPreservesOtherFieldsAndRejectsInvalidSnapshot()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "settings.json");
            File.WriteAllText(path, """{"LowBatteryThreshold":17,"Island":{"Future":42}}""");
            var settings = new AppSettings();
            Assert.True(settings.TrySaveIslandAt(path, new IslandOptions { Enabled = true }));
            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(17, saved.RootElement.GetProperty("LowBatteryThreshold").GetInt32());
            Assert.Equal(42, saved.RootElement.GetProperty("Island").GetProperty("Future").GetInt32());
            File.WriteAllText(path, "{");
            Assert.False(settings.TrySaveIslandAt(path, new IslandOptions()));
            Assert.True(settings.Island.Enabled);
            Assert.Equal("{", File.ReadAllText(path));
        }
        finally { directory.Delete(true); }
    }
}
