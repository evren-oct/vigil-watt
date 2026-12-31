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
    [Fact]
    public void CapsuleKeepsIdentityWhileReadingsChange()
    {
        DeviceStatus Make(string id, int? battery) => new()
            { Id = id, Name = "同名", Source = DeviceSource.Hid24G, BatteryPercent = battery };
        var list = new[] { Make("d", 0), Make("a", null), Make("b", 30), Make("c", 25) };
        var options = new IslandOptions { Preferred = "c" };
        Assert.Equal(new[] { "c", "a", "b" }, options.CapsuleIds(list, 0, out int extra));
        Assert.Equal(1, extra);
        Assert.Equal("d", Assert.Single((options with { DeviceMode = IslandDeviceMode.Lowest }).CapsuleIds(list, 0, out _)));
        Assert.Equal("a", Assert.Single((options with { DeviceMode = IslandDeviceMode.Rotate }).CapsuleIds(list, 5, out _)));
        list[3].IsOnline = false;
        Assert.Equal("a", Assert.Single((options with { Mini = true }).CapsuleIds(list, 0, out _)));
        Assert.Equal(new[] { "a", "b", "d" }, options.CapsuleIds(list.Reverse(), 0, out extra));
        Assert.Equal(0, extra);
    }

    [Theory]
    [InlineData(IslandHideStyle.Brand, 30)]
    [InlineData(IslandHideStyle.Strip, 6)]
    [InlineData(IslandHideStyle.Invisible, 3)]
    public void EdgeHandlesRespectDpiAndNegativeOrigin(IslandHideStyle style, int thickness)
    {
        var work = new IslandRect(-1920, -300, 1920, 1080);
        var rect = new IslandRect(-1800, 100, 260, 72);
        var left = IslandLayout.DockRect(work, rect, IslandSnapAnchor.Left, 1.5, true, style);
        Assert.Equal(work.X, left.X);
        Assert.Equal(thickness, left.Width);
        var corner = IslandLayout.DockRect(work, rect, IslandSnapAnchor.BottomRight, 1.5, true, style);
        Assert.Equal(work.Right, corner.Right);
        Assert.Equal(work.Bottom, corner.Bottom);
        Assert.Equal(thickness, corner.Height);
    }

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
        // 居中相对于各自的工作区，换屏后屏幕绝对坐标应当改变。
        foreach (var work in new[] { new IslandRect(0, 0, 2560, 1400),
            new IslandRect(0, 0, 1920, 1080), new IslandRect(-1920, -80, 1920, 1080) })
        {
            var rect = IslandLayout.Place(work, 320, 96, 1, options);
            Assert.Equal(work.X + work.Width / 2, rect.X + rect.Width / 2);
            Assert.Equal(work.Y + 8, rect.Y);
        }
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

    [Theory]
    [InlineData(3480, 333, 3803, 374, 3132, 333, IslandSnapAnchor.Right)]
    [InlineData(3171, 284, 3456, 308, 3132, 284, IslandSnapAnchor.Right)]
    [InlineData(-120, -80, 220, 200, 12, 12, IslandSnapAnchor.TopLeft)]
    [InlineData(3440, 1500, 3600, 1900, 3132, 1300, IslandSnapAnchor.BottomRight)]
    [InlineData(3119, 300, 3500, 600, 3119, 300, IslandSnapAnchor.None)]
    public void SnapPreviewAndReleaseAgreeAfterOvershoot(int x, int y, int px, int py,
        int expectedX, int expectedY, IslandSnapAnchor anchor)
    {
        var work = new IslandRect(0, 0, 3840, 2088);
        var rect = new IslandRect(x, y, 696, 776);
        var pointer = new IslandPoint(px, py);
        var preview = IslandLayout.Snap(rect, work, 1.5, true, 16, 8, false, pointer);
        var release = IslandLayout.Snap(rect, work, 1.5, true, 16, 8, true, pointer);
        Assert.Equal(preview, release);
        Assert.Equal(anchor, release.Anchor);
        Assert.Equal(new IslandRect(expectedX, expectedY, 696, 776), release.Rect);
        Assert.Equal(rect, IslandLayout.Snap(rect, work, 1.5, false, 16, 8, false, pointer).Rect);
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
    public void DockingDistinguishesDefaultPlacementFromSavedSnaps()
    {
        var defaults = new IslandOptions();
        Assert.False(IslandLayout.IsDocked(defaults));
        Assert.True(IslandLayout.IsDocked(defaults with { EdgeDocked = true }));
        var saved = defaults with { Anchor = IslandSnapAnchor.Left, PositionX = 8 };
        Assert.True(IslandLayout.IsDocked(saved));
        Assert.False(IslandLayout.IsDocked(saved with { SnapEdges = false }));
        Assert.False(IslandLayout.IsDocked(saved with { PositionMode = IslandPositionMode.Fixed }));
        Assert.False(IslandLayout.IsDocked(saved with { Anchor = IslandSnapAnchor.None }));
    }

    [Theory]
    [InlineData(IslandSnapAnchor.Left, -1920, 300, 9, 66)]
    [InlineData(IslandSnapAnchor.Right, -9, 300, 9, 66)]
    [InlineData(IslandSnapAnchor.Top, -853, -100, 96, 9)]
    [InlineData(IslandSnapAnchor.Bottom, -853, 931, 96, 9)]
    [InlineData(IslandSnapAnchor.TopLeft, -1920, -100, 96, 9)]
    [InlineData(IslandSnapAnchor.BottomRight, -96, 931, 96, 9)]
    public void EdgeHandleStaysOnMonitorAndInsideRevealedPanel(IslandSnapAnchor anchor,
        int x, int y, int width, int height)
    {
        var work = new IslandRect(-1920, -100, 1920, 1040);
        var capsule = new IslandRect(-900, 300, 191, 66);
        var handle = IslandLayout.DockRect(work, capsule, anchor, 1.5, true);
        Assert.Equal(new IslandRect(x, y, width, height), handle);
        var expanded = IslandLayout.Expand(work, capsule, 696, 681, 1.5, new IslandOptions { Anchor = anchor });
        var panel = IslandLayout.DockRect(work, expanded, anchor, 1.5, false);
        Assert.True(panel.X <= handle.X && panel.Right >= handle.Right);
        Assert.True(panel.Y <= handle.Y && panel.Bottom >= handle.Bottom);
    }

    [Fact]
    public void HoverExitHonorsPinAndKeyboard()
    {
        var options = new IslandOptions();
        Assert.Equal(330, IslandLayout.PointerDelay(true, true, false, false, options));
        Assert.Equal(400, IslandLayout.PointerDelay(false, false, false, false, options, true));
        Assert.Equal(1000, IslandLayout.PointerDelay(false, true, false, false, options, true));
        Assert.Equal(0, IslandLayout.PointerDelay(false, true, false, false, options with { AutoHide = false }, true));
        Assert.Equal(0, IslandLayout.PointerDelay(false, true, true, false, options, true));
        Assert.Equal(0, IslandLayout.PointerDelay(false, false, false, true, options, true));
        var manual = options with { Hover = false, WakeMs = 250 };
        Assert.Equal(250, IslandLayout.PointerDelay(true, true, false, false, manual, true, true));
        Assert.Equal(0, IslandLayout.PointerDelay(true, true, false, false, manual, true));
        Assert.Equal(0, IslandLayout.PointerDelay(false, true, false, false, manual, true, true));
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
