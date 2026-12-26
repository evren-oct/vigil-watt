using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Ajazz;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Ajazz 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class AjazzTelemetryTests
{
    [Theory]
    [InlineData(0x2167, "F0300000000000003201")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = AjazzPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_a8a4&pid_" + product.ToString("X4"),
            VendorId = 0xA8A4, ProductId = (ushort)product,
            UsagePage = 0xFF01, Usage = 16, InputReportLength = (ushort)length,
            OutputReportLength = 64
        };
        var info = Device(pid, 64);
        var plugin = new AjazzPlugin();
        Assert.True(plugin.MatchesMouse(info));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(AjazzPlugin.CanQueryKeyboard(info, operation));
        Assert.True(AjazzPlugin.CanQueryKeyboard(new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#vid_3151&pid_4011&mi_02", VendorId = 0x3151, ProductId = 0x4011,
            UsagePage = 0xFFFF, Usage = 2, FeatureReportLength = 65
        }, ActiveOperation.BatteryRead));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo { DevicePath = @"\\?\hid#bluetooth" }));
        Assert.False(reader.Matches(Device(0, 64)));
        Assert.False(reader.Matches(Device(pid, 63)));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(reader.AllowsActiveOperation(info, operation));
        foreach (var capability in Enum.GetValues<DeviceCapability>())
            Assert.Equal(CapabilityState.Unverified, reader.CapabilityOf(info, capability));
        var spec = Assert.IsType<ProtocolSpec>(reader.Resolve(info));
        Assert.Null(spec.Active);
        var frame = new byte[64];
        Convert.FromHexString(sample).CopyTo(frame, 0);
        var parsed = FrameReader.Read(spec.Passive!, frame);
        Assert.Equal(50, parsed?.Percent);
        Assert.Equal(ChargingState.Charging, parsed?.Charging);
        Assert.Null(FrameReader.Read(spec.Passive!, frame[..^1]));
        frame[1] ^= 1;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
        frame[1] ^= 1;
        frame[8] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }

    [Fact]
    public void PassiveTableSelectsActiveDpiWithoutInventingBatteryOrSecondAxis()
    {
        var plugin = new AjazzPlugin();
        var input = new byte[64];
        Convert.FromHexString("F00E").CopyTo(input, 0);
        Convert.FromHexString("0303025802B0046009").CopyTo(input, 10);
        var now = DateTimeOffset.UtcNow;
        var pointer = plugin.DecodeTable(input, now);
        Assert.Equal(1200, pointer.DpiX.Value);
        Assert.False(pointer.DpiY.HasValue);
        Assert.Equal(2, pointer.DpiLevel.Value);
        Assert.Equal(3, pointer.DpiLevelCount.Value);
        Assert.Equal(500, pointer.ReportRateSettingHz.Value);
        Assert.Equal(now, pointer.DpiX.ObservedAt);
        Assert.Equal(now, pointer.ReportRateSettingHz.ObservedAt);
        var reader = AjazzPlugin.CreateReader();
        Assert.Null(FrameReader.Read(reader.SpecOf("nj07-v1")!.Passive!, input));
        Assert.Equal(SpecImplementation.None, reader.SpecOf("nj07-table")!.Implementation);
        Assert.False(plugin.DecodeTable(input[..^1], now).HasAny);
        foreach (var (index, value) in new (int, byte)[] {
            (0, 0), (1, 15), (10, 0), (10, 5), (11, 7), (11, 1), (12, 0), (15, 177), (16, 255) })
        {
            var bad = (byte[])input.Clone();
            bad[index] = value;
            Assert.False(plugin.DecodeTable(bad, now).HasAny);
        }
        input[12] = 3;
        foreach (byte fill in new byte[] { 0, 255 })
        {
            input.AsSpan(14, 3).Fill(fill);
            Assert.False(plugin.DecodeTable(input, now).HasAny);
        }
    }

    [Fact]
    public void KeyboardReplyNeedsOriginalUsbSessionAndLivePermission()
    {
        static HidDeviceInfo Keyboard(string path) => new()
        {
            DevicePath = path, VendorId = 0x3151, ProductId = 0x4011,
            UsagePage = 0xFFFF, Usage = 2, FeatureReportLength = 65
        };
        var info = Keyboard(@"\\?\HID#VID_3151&PID_4011&MI_02#unit");
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.Equal(operation == ActiveOperation.BatteryRead, AjazzPlugin.CanQueryKeyboard(info, operation));
        Assert.False(AjazzPlugin.CanQueryKeyboard(
            Keyboard(@"\\?\hid#bluetooth#vid_3151&pid_4011"), ActiveOperation.BatteryRead));
        Assert.False(AjazzPlugin.CanQueryKeyboard(
            Keyboard(@"\\?\hid#vid_3151&pid_4012"), ActiveOperation.BatteryRead));

        using var first = new HidDeviceHandle(info, new MemoryStream());
        using var next = new HidDeviceHandle(info, new MemoryStream());
        bool enabled = true;
        first.Authorize(op => enabled && AjazzPlugin.CanQueryKeyboard(info, op));
        next.Authorize(op => AjazzPlugin.CanQueryKeyboard(info, op));
        Assert.True(AjazzPlugin.CanConsumeReply(first, first.SessionId));
        Assert.False(AjazzPlugin.CanConsumeReply(next, first.SessionId));
        enabled = false;
        Assert.False(AjazzPlugin.CanConsumeReply(first, first.SessionId));
        first.RevokeAuthorization();
        enabled = true;
        Assert.False(AjazzPlugin.CanConsumeReply(first, first.SessionId));
        Assert.True(AjazzPlugin.CanConsumeReply(next, next.SessionId));
    }
}
