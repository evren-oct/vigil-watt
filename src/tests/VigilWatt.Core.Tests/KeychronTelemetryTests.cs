using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Keychron;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Keychron 被动帧边界与主动操作隔离。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class KeychronTelemetryTests
{
    [Theory]
    [InlineData(0xD060, "B406000000000000000000000000000000000000B2")]
    public void AcceptsOnlyKnownInterfaceAndValidBattery(int pid, string sample)
    {
        var reader = KeychronPlugin.CreateReader();
        HidDeviceInfo Device(int product, int length) => new()
        {
            DevicePath = @"\\?\hid#vid_3434&pid_" + product.ToString("X4"),
            VendorId = 0x3434, ProductId = (ushort)product,
            UsagePage = 0xFFC1, Usage = 1, InputReportLength = (ushort)length,
            OutputReportLength = 64
        };
        var info = Device(pid, 64);
        var plugin = new KeychronPlugin();
        Assert.True(plugin.MatchesMouse(info));
        Assert.False(plugin.MatchesMouse(new HidDeviceInfo { DevicePath = @"\\?\hid#bluetooth" }));
        Assert.False(reader.Matches(Device(0, 64)));
        Assert.False(reader.Matches(Device(pid, 63)));
        foreach (var operation in Enum.GetValues<ActiveOperation>())
            Assert.False(reader.AllowsActiveOperation(info, operation));
        foreach (var capability in Enum.GetValues<DeviceCapability>())
            Assert.Equal(CapabilityState.Unverified, reader.CapabilityOf(info, capability));
        Assert.False(reader.Matches(Device(0xD029, 64)));
        Assert.False(reader.Matches(Device(0xD028, 64)));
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
        frame[20] = 255;
        Assert.Null(FrameReader.Read(spec.Passive!, frame));
    }

    private static LauncherSession NewSession()
    {
        var info = new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#vid_3434&pid_d060", VendorId = 0x3434, ProductId = 0xD060,
            UsagePage = 0xFFC1, Usage = 1, InputReportLength = 64, OutputReportLength = 64
        };
        var spec = Assert.IsType<ProtocolSpec>(KeychronPlugin.CreateReader().Resolve(info));
        Assert.Equal(nameof(LauncherSession), spec.CodeFamily);
        return new LauncherSession(info, spec);
    }

    private static byte[] Identity(int version = 5, int length = 21)
    {
        var frame = new byte[length];
        Convert.FromHexString("B6020500343460D0030100").CopyTo(frame, 0);
        frame[2] = (byte)version;
        return frame;
    }

    private static byte[] Status()
    {
        var frame = new byte[64];
        Convert.FromHexString("B40600112030900120034006").CopyTo(frame, 0);
        frame[17] = 3;
        frame[20] = 73;
        frame[44] = 0;
        frame[45] = 1;
        frame[46] = 2;
        frame[50] = 3;
        return frame;
    }

    [Theory]
    [InlineData(5, 21)]
    [InlineData(6, 64)]
    public void ProbePairsOnlyOneStatusWithUsbIdentity(int version, int length)
    {
        var session = NewSession();
        var now = DateTimeOffset.UtcNow;
        Assert.Null(session.Accept(Identity(version, length), 100, now, true));
        var reading = session.Accept(Status(), 200, now, true);
        Assert.Equal(73, reading?.Percent);
        Assert.Equal(800, reading?.Pointer.DpiX.Value);
        Assert.Equal(2, session.InitialPointer.DpiLevel.Value);
        Assert.Equal(3, session.InitialPointer.DpiLevelCount.Value);
        Assert.Equal(500, session.InitialPointer.ReportRateSettingHz.Value);
        Assert.Equal(now, session.InitialPointer.DpiX.ObservedAt);
        Assert.False(session.Accept(Status(), 300, now)?.Pointer.HasAny);
    }

    [Theory]
    [InlineData(5, 61, 1, false, true)]
    [InlineData(6, 14, 2, true, false)]
    [InlineData(6, 14, 3, false, false)]
    [InlineData(6, 61, 3, true, true)]
    [InlineData(5, 3, 19, false, true)]
    [InlineData(5, 3, 49, true, false)]
    [InlineData(5, 45, 5, true, false)]
    [InlineData(5, 17, 0, false, true)]
    [InlineData(5, 8, 33, false, true)]
    [InlineData(5, 50, 0, true, false)]
    public void SeparateOrInvalidTablesDoNotInventFallbacks(
        int version, int offset, int value, bool dpi, bool rate)
    {
        var session = NewSession();
        var identity = Identity(version);
        var status = Status();
        if (offset == 14) identity[offset] = (byte)value;
        else status[offset] = (byte)value;
        session.Accept(identity, 1, default);
        var reading = session.Accept(status, 2, default);
        Assert.Equal(73, reading?.Percent);
        Assert.Equal(dpi, reading?.Pointer.DpiX.HasValue);
        Assert.Equal(dpi, reading?.Pointer.DpiLevel.HasValue);
        Assert.Equal(rate, reading?.Pointer.ReportRateSettingHz.HasValue);
    }

    [Fact]
    public void NeverReuseContextAcrossTimeoutMalformedStatusOrNewHandle()
    {
        var session = NewSession();
        session.Accept(Identity(), 0, default);
        Assert.False(NewSession().Accept(Status(), 5, default)?.Pointer.HasAny);
        Assert.False(session.Accept(Status(), 2001, default)?.Pointer.HasAny);
        session.Accept(Identity(), 2100, default);
        Assert.Null(session.Accept(Status()[..^1], 2101, default));
        Assert.False(session.Accept(Status(), 2102, default)?.Pointer.HasAny);
        session.Accept(Identity(), 2200, default);
        var wireless = Identity();
        wireless[10] = 1;
        session.Accept(wireless, 2201, default);
        Assert.False(session.Accept(Status(), 2202, default)?.Pointer.HasAny);
        session.Accept(Identity(7), 2300, default);
        Assert.False(session.Accept(Status(), 2301, default)?.Pointer.HasAny);
    }

    [Fact]
    public void ConflictingIdentityEndsTheOldSession()
    {
        var session = NewSession();
        session.Accept(Identity(), 1, default);
        var receiver = Identity();
        receiver[6] = 0x29;
        session.Accept(receiver, 2, default);
        Assert.True(session.IdentityChanged);
        Assert.Null(session.Accept(Status(), 3, default));
        Assert.Null(session.Accept(Identity(), 4, default));
        Assert.Null(session.Accept(Status(), 5, default));
    }
}
