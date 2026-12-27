using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.AttackShark;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 AttackShark 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class AttackSharkTelemetryTests
{
    [Theory]
    [InlineData(0xFA60, "0355400332")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = AttackSharkPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_1d57&pid_" + product.ToString("X4"),
            VendorId = 0x1D57, ProductId = (ushort)product,
            UsagePage = 0x000A, Usage = 0, InputReportLength = (ushort)length,
            OutputReportLength = 0
        };
        var info = Device(pid, 5);
        var plugin = new AttackSharkPlugin();
        Assert.True(plugin.MatchesMouse(info));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo
        {
            DevicePath = info.DevicePath, VendorId = info.VendorId, ProductId = info.ProductId,
            UsagePage = 0x000C, Usage = 1, InputReportLength = 5
        }));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#bluetooth",
            VendorId = info.VendorId, ProductId = info.ProductId,
            UsagePage = info.UsagePage, Usage = info.Usage, InputReportLength = info.InputReportLength
        }));
        Assert.False(reader.Matches(Device(0, 5)));
        Assert.False(reader.Matches(Device(pid, 4)));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(reader.AllowsActiveOperation(info, operation));
        foreach (var capability in Enum.GetValues<DeviceCapability>())
            Assert.Equal(CapabilityState.Unverified, reader.CapabilityOf(info, capability));
        var spec = Assert.IsType<ProtocolSpec>(reader.Resolve(info));
        Assert.Null(spec.Active);
        var frame = new byte[5];
        Convert.FromHexString(sample).CopyTo(frame, 0);
        var parsed = FrameReader.Read(spec.Passive!, frame);
        Assert.Equal(50, parsed?.Percent);
        Assert.Equal(ChargingState.Charging, parsed?.Charging);
        Assert.Null(FrameReader.Read(spec.Passive!, frame[..^1]));
        frame[1] ^= 1;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
        frame[1] ^= 1;
        frame[2] = 0x50;
        Assert.Null(AttackSharkPlugin.ReadStatus(spec, frame));
        frame[2] = 0x40;
        frame[3] = 2;
        Assert.Null(AttackSharkPlugin.ReadStatus(spec, frame));
        frame[3] = 1;
        Assert.Equal(ChargingState.Discharging, AttackSharkPlugin.ReadStatus(spec, frame)?.Charging);
        frame[4] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }

    [Theory]
    [InlineData("0355100100", 1)]
    [InlineData("0355100600", 6)]
    [InlineData("0355100000", null)]
    [InlineData("0355100700", null)]
    [InlineData("03551001", null)]
    [InlineData("0310100100", null)]
    [InlineData("0355400101", null)]
    public void OnlyValidStageEventsYieldPhysicalSlot(string hex, int? expected)
    {
        var plugin = new AttackSharkPlugin();
        var reader = AttackSharkPlugin.CreateReader();
        var input = Convert.FromHexString(hex);
        Assert.Equal(expected, plugin.ReadStage(input));
        if (expected.HasValue)
            Assert.Null(AttackSharkPlugin.ReadStatus(reader.SpecOf("x11-status")!, input));
    }

    [Theory]
    [InlineData("0310400107", true)]
    [InlineData("038540030A", true)]
    [InlineData("031040010B", false)]
    [InlineData("0310400207", false)]
    [InlineData("0310500107", false)]
    [InlineData("03104001", false)]
    [InlineData("0010400107", false)]
    public void ReprobeOnlyOnValidForeignBattery(string hex, bool expected)
    {
        var spec = AttackSharkPlugin.CreateReader().SpecOf("x11-status")!;
        var frame = Convert.FromHexString(hex);
        Assert.Equal(expected, new AttackSharkPlugin().ChangedModel(frame));
        Assert.Null(AttackSharkPlugin.ReadStatus(spec, frame));
    }
}
