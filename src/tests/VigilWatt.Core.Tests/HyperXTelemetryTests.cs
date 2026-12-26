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
    [Fact]
    public void UnregisteredMouseCannotResumeOnMatchingSessionNumber()
    {
        var plugin = new HyperXPlugin();
        var stale = new DeviceStatus { Id = "old", Name = "Haste", Source = default, SessionId = 42 };
        Assert.False(plugin.CanAcceptMouseFrame(stale, 42));
        Assert.False(plugin.CanAcceptMouseFrame(stale, 43));
        plugin.RevokeWrites();
        Assert.False(plugin.CanAcceptMouseFrame(stale, 42));
    }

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

    [Fact]
    public void LiveRecordingRequiresCorrectSlotAndEnabledPhysicalStage()
    {
        var request = new byte[64];
        var reply = new byte[64];
        Convert.FromHexString("320200").CopyTo(request, 0);
        Convert.FromHexString("3302101504").CopyTo(reply, 0);
        reply[25] = 7;
        reply[26] = 2;
        var result = HasteTableRecording.Decode(request, reply);
        Assert.Equal(26000, result?.Dpi);
        Assert.Equal(3, result?.Level);
        Assert.Equal(3, result?.Count);
        Assert.Equal(500, result?.RateHz);
        Assert.Null(HasteTableRecording.Decode(request, reply[..^1]));
        Assert.Null(HasteTableRecording.Decode(request[..^1], reply));
        request[2] = 1;
        Assert.Null(HasteTableRecording.Decode(request, reply));
        request[2] = 0;
        request[^1] = 1;
        Assert.Null(HasteTableRecording.Decode(request, reply));
        request[^1] = 0;
        foreach (var index in new[] { 0, 1, 2, 3, 4, 25 })
        {
            var bad = (byte[])reply.Clone();
            bad[index] = 255;
            Assert.Null(HasteTableRecording.Decode(request, bad));
        }
        reply[4] = 1;
        Assert.Null(HasteTableRecording.Decode(request, reply));
        reply[4] = 0;
        reply[3] = 0;
        Assert.Null(HasteTableRecording.Decode(request, reply));
    }
}
