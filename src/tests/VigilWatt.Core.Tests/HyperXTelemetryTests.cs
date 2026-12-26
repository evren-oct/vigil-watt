using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.HyperX;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 HyperX 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class HyperXTelemetryTests
{
    [Theory]
    [InlineData(0x0BB8, "51023201")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = HyperXPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_03f0&pid_" + product.ToString("X4"),
            VendorId = 0x03F0, ProductId = (ushort)product,
            UsagePage = 0xFF90, Usage = 65280, InputReportLength = (ushort)length,
            OutputReportLength = 64
        };
        var info = Device(pid, 64);
        var plugin = new HyperXPlugin();
        Assert.True(plugin.MatchesMouse(info));
        Assert.Equal(TimeSpan.Zero, plugin.SilenceFor(info));
        var headset = new HidDeviceInfo { DevicePath = "cf2", VendorId = 0x03F0,
            ProductId = 0x0AC1, UsagePage = 0xFF90 };
        Assert.False(plugin.MatchesMouse(headset));
        Assert.Equal(TimeSpan.FromSeconds(180), plugin.SilenceFor(headset));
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
        Assert.False(reader.Matches(Device(0x0AB8, 64)));
        frame[3] = 3;
        Assert.Equal(ChargingState.Unknown, FrameReader.Read(spec.Passive!, frame)?.Charging);
        frame[3] = 2;
        frame[2] = 100;
        Assert.Equal(ChargingState.Full, FrameReader.Read(spec.Passive!, frame)?.Charging);
        frame[2] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }
}
