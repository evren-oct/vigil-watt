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
            DevicePath = "ak870", VendorId = 0x3151, ProductId = 0x4011,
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
}
