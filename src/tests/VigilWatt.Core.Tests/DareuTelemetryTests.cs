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
        frame[2] = 1;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
        frame[2] = 0;
        frame[6] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }

    [Theory]
    [InlineData("08080000020405500253", 3, 5)]
    [InlineData("08080000020401540055", 1, 1)]
    [InlineData("08080000020405510253", null, null)]
    [InlineData("08080000020405500254", null, null)]
    [InlineData("08080000020405500550", null, null)]
    [InlineData("080800000204064F0055", null, null)]
    [InlineData("080800000C0405500253", null, null)]
    [InlineData("08080000020205500253", null, null)]
    [InlineData("08070000020405500253", null, null)]
    public void HeaderRequiresTwoValidPairs(string hex, int? level, int? count)
    {
        var frame = new byte[17];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        var plugin = new DareuPlugin();
        var info = Mouse(0x1117);
        var now = DateTimeOffset.UtcNow;
        var result = plugin.ReadPointer(info, frame, now);
        Assert.Equal(level, result.DpiLevel.Value);
        Assert.Equal(count, result.DpiLevelCount.Value);
        Assert.False(result.DpiX.HasValue);
        Assert.False(result.ReportRateSettingHz.HasValue);
        if (level.HasValue) Assert.Equal(now, result.DpiLevel.ObservedAt);
        Assert.False(plugin.ReadPointer(info, frame[..^1], now).HasAny);
    }

    [Theory]
    [InlineData(0x1117, "0808000000020154", 1000)]
    [InlineData(0x1117, "0808000000021045", null)]
    [InlineData(0x1196, "0808000000024015", 8000)]
    [InlineData(0x1196, "0808000000024016", null)]
    [InlineData(0x1196, "0808000000020352", null)]
    [InlineData(0x1196, "0808010000020154", null)]
    [InlineData(0x1154, "0808000000020154", null)]
    public void RateIsBoundToDirectModel(int pid, string hex, int? hz)
    {
        var frame = new byte[17];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        var result = new DareuPlugin().ReadPointer(Mouse((ushort)pid), frame, DateTimeOffset.UtcNow);
        Assert.Equal(hz, result.ReportRateSettingHz.Value);
        Assert.False(result.DpiLevel.HasValue);
    }

    private static HidDeviceInfo Mouse(ushort pid) => new()
    {
        DevicePath = @"\\?\hid#vid_260d&pid_" + pid.ToString("X4"),
        VendorId = 0x260D, ProductId = pid, UsagePage = 0xFF02, Usage = 2,
        InputReportLength = 17, OutputReportLength = 17
    };
}
