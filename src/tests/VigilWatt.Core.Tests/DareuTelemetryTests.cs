using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Dareu;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Dareu 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class DareuTelemetryTests
{
    [Theory]
    [InlineData(0x1117, "0804000000003201")]
    [InlineData(0x1196, "0804000000003201")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = DareuPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_260d&pid_" + product.ToString("X4"),
            SerialNumber = "unit", VendorId = 0x260D, ProductId = (ushort)product,
            UsagePage = 0xFF02, Usage = 2, InputReportLength = (ushort)length,
            OutputReportLength = 17
        };
        var info = Device(pid, 17);
        var plugin = new DareuPlugin();
        Assert.True(plugin.MatchesMouse(info));
        HidDeviceInfo Service(string serial) => new()
        {
            DevicePath = @"\\?\hid#vid_260d&service", VendorId = info.VendorId,
            ProductId = info.ProductId, SerialNumber = serial, UsagePage = 0xFF05, Usage = 0
        };
        Assert.False(reader.Matches(Device(0x1114, 17)));
        Assert.False(reader.Matches(Device(0x1154, 17)));
        Assert.False(plugin.HasService(info, [info]));
        Assert.False(plugin.HasService(info, [info, Service("other")]));
        Assert.True(plugin.HasService(info, [info, Service("unit")]));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo { DevicePath = @"\\?\hid#bluetooth" }));
        Assert.False(reader.Matches(Device(0, 17)));
        Assert.False(reader.Matches(Device(pid, 16)));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(reader.AllowsActiveOperation(info, operation));
        foreach (var capability in Enum.GetValues<DeviceCapability>())
            Assert.Equal(CapabilityState.Unverified, reader.CapabilityOf(info, capability));
        var spec = Assert.IsType<ProtocolSpec>(reader.Resolve(info));
        Assert.Null(spec.Active);
        var frame = new byte[17];
        Convert.FromHexString(sample).CopyTo(frame, 0);
        var parsed = FrameReader.Read(spec.Passive!, frame);
        Assert.Equal(50, parsed?.Percent);
        Assert.Equal(ChargingState.Charging, parsed?.Charging);
        Assert.Null(FrameReader.Read(spec.Passive!, frame[..^1]));
        frame[1] ^= 1;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
        frame[1] ^= 1;
        frame[6] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }
}
