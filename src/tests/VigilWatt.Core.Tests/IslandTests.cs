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
        Assert.Equal((800, 8, 320, 48), IslandLayout.Place(0, 0, 1920, 1080, 1, 320, 48));
        Assert.Equal((760, 70, 400, 60), IslandLayout.Place(0, 60, 1920, 1020, 1.25, 320, 48));
        Assert.Equal((-1308, -88, 696, 300), IslandLayout.Place(-1920, -100, 1920, 1040, 1.5, 464, 200));
        Assert.Equal((24, 70, 320, 180), IslandLayout.Place(24, 70, 320, 180, 2, 464, 500));
    }

    [Fact]
    public void FixedPositionUsesNineGridAndEdgeGap()
    {
        var work = new IslandRect(0, 0, 1000, 800);
        Assert.Equal(new IslandRect(8, 8, 320, 96), IslandLayout.Place(work, 320, 96, 1,
            new IslandOptions { PositionMode = IslandPositionMode.Fixed, FixedPosition = IslandFixedPosition.TopLeft }));
        Assert.Equal(new IslandRect(340, 8, 320, 96), IslandLayout.Place(work, 320, 96, 1,
            new IslandOptions { PositionMode = IslandPositionMode.Fixed, FixedPosition = IslandFixedPosition.Top }));
        Assert.Equal(new IslandRect(672, 696, 320, 96), IslandLayout.Place(work, 320, 96, 1,
            new IslandOptions { PositionMode = IslandPositionMode.Fixed, FixedPosition = IslandFixedPosition.BottomRight }));
    }

    [Fact]
    public void FreePlacementRoundTripsThroughCapturedAnchor()
    {
        var work = new IslandRect(-1920, -200, 1920, 1080);
        var options = new IslandOptions
        {
            Anchor = IslandSnapAnchor.BottomRight,
            PositionX = 12,
            PositionY = 10
        };
        var placed = IslandLayout.Place(work, 320, 96, 1.5, options);
        var captured = IslandLayout.Capture(work, placed, options.Anchor, 1.5);
        var restored = IslandLayout.Place(work, placed.Width, placed.Height, 1.5,
            options with { Anchor = captured.Anchor, PositionX = captured.OffsetX, PositionY = captured.OffsetY });
        Assert.Equal(placed, restored);
    }

    [Fact]
    public void TopCenterAnchorStaysCenteredWhenWorkAreaChanges()
    {
        var options = new IslandOptions { Anchor = IslandSnapAnchor.Top, PositionX = 0, PositionY = 8 };
        var wide = IslandLayout.Place(new IslandRect(0, 0, 2560, 1400), 320, 96, 1, options);
        var narrow = IslandLayout.Place(new IslandRect(0, 0, 1920, 1080), 320, 96, 1, options);
        Assert.Equal(wide.X + wide.Width / 2, narrow.X + narrow.Width / 2);
        Assert.Equal(8, narrow.Y);
    }

    [Fact]
    public void ExpansionFollowsAnchoredEdgesAndNeverMovesBase()
    {
        var work = new IslandRect(0, 0, 1200, 800);
        var topBase = new IslandRect(440, 8, 320, 96);
        var top = IslandLayout.Expand(work, topBase, 600, 400, 1,
            new IslandOptions { Anchor = IslandSnapAnchor.Top });
        Assert.Equal(topBase.Y, top.Y);
        Assert.Equal(topBase.X + topBase.Width / 2, top.X + top.Width / 2);

        var bottomBase = new IslandRect(440, 696, 320, 96);
        var bottom = IslandLayout.Expand(work, bottomBase, 600, 400, 1,
            new IslandOptions { Anchor = IslandSnapAnchor.Bottom });
        Assert.Equal(bottomBase.Bottom, bottom.Bottom);
        Assert.Equal(bottomBase.X + bottomBase.Width / 2, bottom.X + bottom.Width / 2);
    }

    [Fact]
    public void AvailableSizeLimitsExpansionTowardAnchoredSide()
    {
        var work = new IslandRect(0, 0, 1200, 800);
        var baseRect = new IslandRect(440, 696, 320, 96);
        var available = IslandLayout.AvailableSize(work, baseRect, 1,
            new IslandOptions { Anchor = IslandSnapAnchor.Bottom, EdgeGap = 8 });
        Assert.Equal(784, available.Height);
    }

    [Theory]
    [InlineData(IslandSnapAnchor.Top)]
    [InlineData(IslandSnapAnchor.Bottom)]
    [InlineData(IslandSnapAnchor.Left)]
    [InlineData(IslandSnapAnchor.Right)]
    [InlineData(IslandSnapAnchor.TopLeft)]
    [InlineData(IslandSnapAnchor.TopRight)]
    [InlineData(IslandSnapAnchor.BottomLeft)]
    [InlineData(IslandSnapAnchor.BottomRight)]
    public void SnappedExpandedRectRoundTripsThroughBaseAnchor(IslandSnapAnchor anchor)
    {
        var work = new IslandRect(0, 0, 1200, 800);
        var visible = new IslandRect(8, 8, 464, 300);
        var options = new IslandOptions { Anchor = anchor };
        var baseRect = IslandLayout.BaseForVisible(visible, 214, 48, anchor, options);
        var restored = IslandLayout.Expand(work, baseRect, visible.Width, visible.Height, 1, options);
        Assert.Equal(visible, restored);
    }

    [Fact]
    public void SnapHandlesCornersNegativeOriginsDpiAndPointerAtEdge()
    {
        var work = new IslandRect(-1920, -100, 1920, 1040);
        var nearTopLeft = new IslandRect(-1918, -98, 300, 100);
        var snapped = IslandLayout.Snap(nearTopLeft, work, 1, true, 16, 8);
        Assert.Equal(new IslandRect(-1912, -92, 300, 100), snapped.Rect);
        Assert.Equal(IslandSnapAnchor.Top | IslandSnapAnchor.Left, snapped.Anchor);

        var nearBottomRight = new IslandRect(-316, 824, 300, 100);
        var corner = IslandLayout.Snap(nearBottomRight, work, 1, true, 16, 8);
        Assert.Equal(work.Right - 8, corner.Rect.Right);
        Assert.Equal(work.Bottom - 8, corner.Rect.Bottom);
        Assert.Equal(IslandSnapAnchor.Bottom | IslandSnapAnchor.Right, corner.Anchor);

        var far = new IslandRect(-700, -10, 300, 100);
        Assert.Equal(IslandSnapAnchor.None, IslandLayout.Snap(far, work, 1, true, 16, 8).Anchor);
        Assert.Equal(nearTopLeft, IslandLayout.Snap(nearTopLeft, work, 1, false, 16, 8).Rect);

        var highDpi = IslandLayout.Snap(new IslandRect(18, 18, 300, 100),
            new IslandRect(0, 0, 1000, 800), 1.5, true, 16, 8);
        Assert.Equal(12, highDpi.Rect.X);
        Assert.Equal(12, highDpi.Rect.Y);

        var outside = new IslandRect(-500, 100, 300, 100);
        var preview = IslandLayout.Snap(outside, new IslandRect(0, 0, 1000, 800),
            1, true, 16, 8, clampToWork: false);
        Assert.Equal(outside, preview.Rect);

        var pointerSnap = IslandLayout.Snap(new IslandRect(800, -40, 320, 96),
            new IslandRect(0, 0, 1920, 1080), 1, true, 16, 8,
            pointer: new IslandPoint(960, 0));
        Assert.Equal(8, pointerSnap.Rect.Y);
        Assert.Equal(IslandSnapAnchor.Top, pointerSnap.Anchor);
    }

    [Fact]
    public void NewPositionSettingsDefaultAndNormalizeInvalidValues()
    {
        var defaults = JsonSerializer.Deserialize<IslandOptions>("{}")!;
        Assert.Equal(IslandPositionMode.Free, defaults.PositionMode);
        Assert.Equal(IslandFixedPosition.Top, defaults.FixedPosition);
        Assert.Equal(IslandSnapAnchor.Top, defaults.Anchor);
        Assert.Equal(8, defaults.PositionY);
        Assert.True(defaults.RememberPosition);
        Assert.False(defaults.LockPosition);
        Assert.True(defaults.SnapEdges);
        Assert.Equal(16, defaults.SnapDistance);
        Assert.Equal(8, defaults.EdgeGap);
        Assert.Equal(6, defaults.DragThreshold);
        Assert.Equal(IslandExpandDirection.Auto, defaults.ExpandDirection);
        Assert.True(defaults.CrossMonitor);

        var invalid = new IslandOptions
        {
            Anchor = IslandSnapAnchor.Top | IslandSnapAnchor.Bottom |
                IslandSnapAnchor.Left | IslandSnapAnchor.Right,
            SnapDistance = 999,
            EdgeGap = -1,
            DragThreshold = 99,
            ExpandDirection = (IslandExpandDirection)99
        }.Normalize();
        Assert.Equal(IslandSnapAnchor.None, invalid.Anchor);
        Assert.Equal(64, invalid.SnapDistance);
        Assert.Equal(0, invalid.EdgeGap);
        Assert.Equal(32, invalid.DragThreshold);
        Assert.Equal(IslandExpandDirection.Auto, invalid.ExpandDirection);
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
