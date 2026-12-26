using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.SteelSeries;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 SteelSeries 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class SteelSeriesTelemetryTests
{
    [Theory]
    [InlineData(0x183A, "00928B")]
    [InlineData(0x1838, "00D28B")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = SteelSeriesPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_1038&pid_" + product.ToString("X4"),
            VendorId = 0x1038, ProductId = (ushort)product,
            UsagePage = 0xFFC0, Usage = 1, InputReportLength = (ushort)length,
            OutputReportLength = 65
        };
        var info = Device(pid, 65);
        var plugin = new SteelSeriesPlugin();
        Assert.True(plugin.MatchesMouse(info));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo { DevicePath = @"\\?\hid#bluetooth" }));
        Assert.False(reader.Matches(Device(0, 65)));
        Assert.False(reader.Matches(Device(pid, 64)));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(reader.AllowsActiveOperation(info, operation));
        foreach (var capability in Enum.GetValues<DeviceCapability>())
            Assert.Equal(CapabilityState.Unverified, reader.CapabilityOf(info, capability));
        var spec = Assert.IsType<ProtocolSpec>(reader.Resolve(info));
        Assert.Null(spec.Active);
        var frame = new byte[65];
        Convert.FromHexString(sample).CopyTo(frame, 0);
        var parsed = FrameReader.Read(spec.Passive!, frame);
        Assert.Equal(50, parsed?.Percent);
        Assert.Equal(ChargingState.Charging, parsed?.Charging);
        Assert.Null(FrameReader.Read(spec.Passive!, frame[..^1]));
        frame[1] ^= 1;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
        frame[1] ^= 1;
        frame[2] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }

    [Theory]
    [InlineData("aerox3-gen1-1", "009295", ChargingState.Charging)]
    [InlineData("aerox3-gen1-2", "00D215", ChargingState.Discharging)]
    public void ExternalPrefixesRejectOtherTransport(string protocol, string hex, ChargingState charge)
    {
        var spec = SteelSeriesPlugin.CreateReader().SpecOf(protocol)!.Passive!;
        var frame = new byte[65];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        var result = FrameReader.Read(spec, frame);
        Assert.Equal(100, result?.Percent);
        Assert.Equal(charge, result?.Charging);
        frame[1] ^= 0x40;
        Assert.Null(FrameReader.Read(spec, frame));
    }

    [Theory]
    [InlineData(0x183A, 0x92)]
    [InlineData(0x1838, 0xD2)]
    public async Task EmptyLevelSurvivesProbeAndFilterButNotAnomalousJump(int product, int echo)
    {
        var info = new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#vid_1038&pid_" + product.ToString("X4"),
            VendorId = 0x1038, ProductId = (ushort)product,
            UsagePage = 0xFFC0, Usage = 1, InputReportLength = 65, OutputReportLength = 65
        };
        var plugin = new SteelSeriesPlugin();
        var reader = SteelSeriesPlugin.CreateReader();
        var spec = Assert.IsType<ProtocolSpec>(reader.Resolve(info));
        var frames = new byte[65 * 3];
        frames[1] = (byte)(echo ^ 0x40);
        frames[2] = 21;
        frames[66] = (byte)echo;
        frames[67] = 0;
        frames[131] = (byte)echo;
        frames[132] = 0x81;
        using var handle = new HidDeviceHandle(info, new MemoryStream(frames, writable: false));
        var probe = await reader.ProbeAsync(handle, writesEnabled: false);
        Assert.Equal(0, probe?.Percent);
        Assert.Equal(ChargingState.Charging, probe?.Charging);
        Assert.Equal(spec.Name, probe?.Protocol);

        var filter = new BatteryReadingFilter(20, TimeSpan.FromMinutes(5), plugin.MinimumFor(info));
        filter.Seed(5);
        Assert.Equal(ReadingVerdict.Accept, filter.Evaluate(0, DateTimeOffset.UtcNow));
        Assert.Equal(ReadingVerdict.RejectAnomaly, filter.Evaluate(100, DateTimeOffset.UtcNow));
        Assert.Equal(0, filter.LastAcceptedPercent);
        Assert.Equal(2, plugin.MinimumFor(new HidDeviceInfo { DevicePath = "unknown" }));

        var frame = new byte[65];
        frame[1] = (byte)echo;
        for (int code = 0; code <= byte.MaxValue; code++)
        {
            frame[2] = (byte)code;
            var parsed = FrameReader.Read(spec.Passive!, frame);
            int ordinal = code & 127;
            if (ordinal is < 1 or > 21)
            {
                Assert.Null(parsed);
                continue;
            }
            Assert.Equal((ordinal - 1) * 5, parsed?.Percent);
            Assert.Equal(code >= 128 ? ChargingState.Charging : ChargingState.Discharging, parsed?.Charging);
        }
    }
}
