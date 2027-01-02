using System.Buffers.Binary;
using System.Threading.Tasks;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从 K7 Ultra 官方 Feature 0x11/0x06 的帧构造、字段解析与接口判据回归。
/// 2026/12/03 12:00:00 20211
/// 字段表来自官方 M HUB WEB 的 mouseDeviceReadOrder / mouseDeviceReadParser，见 mchose.md §7。
/// </summary>
public sealed class MchoseK7UltraCodecTests
{
    [Fact]
    public void QueryMatchesOfficialInvertedCommand()
    {
        var payload = MchoseK7UltraCodec.BuildBatteryQueryPayload();
        Assert.Equal(MchoseK7UltraCodec.PayloadLength, payload.Length);
        Assert.Equal(0xF9, payload[0]);
        Assert.All(payload[1..], b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void NotificationMatchesOfficialInputReport()
    {
        Assert.True(MchoseK7UltraCodec.IsBatteryNotification(
            Convert.FromHexString("131AF9FFFFFFFF")));
        Assert.True(MchoseK7UltraCodec.IsBatteryNotification(
            Convert.FromHexString("1AF9FFFFFFFF")));
        Assert.False(MchoseK7UltraCodec.IsBatteryNotification(
            Convert.FromHexString("131AFCFFFFFFFF")));
        Assert.False(MchoseK7UltraCodec.IsBatteryNotification(
            Convert.FromHexString("111AF9FFFFFFFF")));
    }

    [Theory]
    [InlineData(0x00, 0x00, 68, 0, ChargingState.Discharging, ConnectionKind.Wired)]
    [InlineData(0x01, 0x01, 68, 0, ChargingState.Discharging, ConnectionKind.Wireless24G)]
    [InlineData(0x01, 0x01, 50, 1, ChargingState.Charging, ConnectionKind.Wireless24G)]
    [InlineData(0x01, 0x01, 100, 2, ChargingState.Full, ConnectionKind.Wireless24G)]
    public void ParsesOfficialFields(byte flags, byte connectMode, int percent, byte charge,
        ChargingState expectedCharging, ConnectionKind expectedConnection)
    {
        var frame = Frame(0x3837, 0x4150, 0x01020304, (byte)(flags | connectMode), (byte)percent, charge);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.True(reading.Connected);
        Assert.Equal(percent, reading.Percent);
        Assert.Equal(expectedCharging, reading.Charging);
        Assert.Equal(expectedConnection, reading.Connection);
        Assert.Equal((ushort)0x3837, reading.Vid);
        Assert.Equal((ushort)0x4150, reading.Pid);
        Assert.Equal(0x01020304u, reading.FirmwareVersion);
    }

    [Fact]
    public void FullAtHundredDischargingIsResolvedBySharedRule()
    {
        var frame = Frame(0x3837, 0x1001, 0, 0x00, 100, 0);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.True(reading.Connected);
        Assert.Equal(ChargingState.Full, reading.Charging);
    }

    [Fact]
    public void ParsesConnectStatusBit()
    {
        var frame = Frame(0x3837, 0x1001, 0, 0x08, 50, 0);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.True(reading.Connected);
        Assert.True(reading.ConnectStatus);
    }

    [Fact]
    public void AcceptsPaddedWindowsBuffer()
    {
        var frame = Frame(0x5253, 0x1021, 0, 0x01, 88, 0, length: 65);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.True(reading.Connected);
        Assert.Equal(88, reading.Percent);
    }

    [Theory]
    [InlineData(0, 0x12)]
    [InlineData(1, 0xFC)]
    public void RejectsWrongEnvelope(int offset, int value)
    {
        var frame = Frame(0x3837, 0x4150, 0, 0x01, 68, 0);
        frame[offset] = (byte)value;
        Assert.False(MchoseK7UltraCodec.TryParse(frame, out _));
    }

    [Fact]
    public void AcceptsBodyIdentityDifferentFromUsbIdentity()
    {
        // A5 同族：dongle 是 3837:100C，回包自报本体 41E4:1101/1102。
        var frame = Frame(0x41E4, 0x1101, 0, 1, 50, 0);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.Equal((ushort)0x41E4, reading.Vid);
        Assert.Equal((ushort)0x1101, reading.Pid);
    }

    [Fact]
    public void ParsesZeroPidAsDisconnected()
    {
        Assert.True(MchoseK7UltraCodec.TryParse(Frame(0x3837, 0, 0, 1, 50, 0), out var reading));
        Assert.False(reading.Connected);
        Assert.Equal(0, reading.Percent);
    }

    [Fact]
    public void AcceptsUnknownChargeStatusButKeepsReading()
    {
        var frame = Frame(0x3837, 0x4150, 0, 1, 50, 3);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.Equal(50, reading.Percent);
        Assert.Equal(ChargingState.Unknown, reading.Charging);
    }

    [Fact]
    public void RejectsTruncatedFramesAndMarksEchoDisconnected()
    {
        Assert.False(MchoseK7UltraCodec.TryParse([], out _));
        Assert.False(MchoseK7UltraCodec.TryParse(Frame(0x3837, 0x4150, 0, 1, 50, 0)[..12], out _));

        var echo = new byte[MchoseK7UltraCodec.ResponseLength];
        echo[0] = MchoseK7UltraCodec.ReportId;
        echo[1] = 0xF9;
        Array.Fill(echo, (byte)0xFF, 2, echo.Length - 2);
        Assert.True(MchoseK7UltraCodec.TryParse(echo, out var reading));
        Assert.False(reading.Connected);
    }

    [Fact]
    public async Task ReadWindowIgnoresEchoUntilValidFrame()
    {
        int calls = 0;
        var valid = Frame(0x3837, 0x4150, 0, 1, 68, 0);

        var result = await MchoseK7UltraProtocol.ReadWindowAsync(
            () => Task.FromResult<byte[]?>(null),
            () => calls++ == 0 ? EchoFrame() : valid,
            windowMs: 1000,
            attempts: 2);

        Assert.True(result.HasValue);
        var reading = result.GetValueOrDefault();
        Assert.True(reading.Connected);
        Assert.Equal(68, reading.Percent);
    }

    [Fact]
    public async Task ReadWindowDoesNotPublishEchoAsLinkEvidence()
    {
        var result = await MchoseK7UltraProtocol.ReadWindowAsync(
            () => Task.FromResult<byte[]?>(null),
            EchoFrame,
            windowMs: 1000,
            attempts: 1);

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadWindowReturnsNullWithoutFeatureFrames()
    {
        var result = await MchoseK7UltraProtocol.ReadWindowAsync(
            () => Task.FromResult<byte[]?>(null),
            () => null,
            windowMs: 1000,
            attempts: 2);

        Assert.Null(result);
    }

    [Fact]
    public void ParsesRealA7V2UltraPlusCaptureFrame()
    {
        // 实机 3837:100B MI_02&Col02 的 GetFeature(0x11, 21) 回包：自报 3837:4021、60%、未充电、2.4G。
        var raw = Convert.FromHexString("11F9C8C7DEBFFAD1FDFBF6C3FFC2FFFFFFFFFFFFFF");
        Assert.True(MchoseK7UltraCodec.TryParse(raw, out var reading));
        Assert.True(reading.Connected);
        Assert.Equal((ushort)0x3837, reading.Vid);
        Assert.Equal((ushort)0x4021, reading.Pid);
        Assert.Equal(0x04022E05u, reading.FirmwareVersion);
        Assert.Equal(60, reading.Percent);
        Assert.Equal(ChargingState.Discharging, reading.Charging);
        Assert.Equal(ConnectionKind.Wireless24G, reading.Connection);
        Assert.True(reading.ConnectStatus);
    }

    [Fact]
    public async Task ReadWindowWaitForNotification_DefersFeatureReadUntilNotificationArrives()
    {
        int inputCalls = 0;
        int featureCalls = 0;
        var notification = Convert.FromHexString("131AF9FFFFFFFF");
        var valid = Convert.FromHexString("11F9C8C7DEBFFAD1FDFBF6C3FFC2FFFFFFFFFFFFFF");

        var result = await MchoseK7UltraProtocol.ReadWindowAsync(
            () => Task.FromResult<byte[]?>(++inputCalls < 3 ? null : notification),
            () =>
            {
                featureCalls++;
                return valid;
            },
            windowMs: 1000,
            attempts: 6,
            waitForNotification: true);

        Assert.Equal(3, inputCalls);
        Assert.Equal(1, featureCalls);
        Assert.True(result.HasValue);
        Assert.Equal(60, result.Value.Percent);
        Assert.Equal((ushort)0x4021, result.Value.Pid);
    }

    [Fact]
    public async Task ReadWindowWaitForNotification_FallsBackOnceAfterTimeoutWindow()
    {
        int featureCalls = 0;
        var valid = Convert.FromHexString("11F9C8C7DEBFFAD1FDFBF6C3FFC2FFFFFFFFFFFFFF");

        var result = await MchoseK7UltraProtocol.ReadWindowAsync(
            () => Task.FromResult<byte[]?>(null),
            () =>
            {
                featureCalls++;
                return valid;
            },
            windowMs: 1000,
            attempts: 3,
            waitForNotification: true);

        Assert.Equal(1, featureCalls);
        Assert.True(result.HasValue);
        Assert.Equal(60, result.Value.Percent);
    }

    [Fact]
    public void SharedA7V2DongleDoesNotUseK7SerialDeviceId()
    {
        var dongle = new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#vid_3837&pid_100b&mi_02&col02#test",
            VendorId = 0x3837,
            ProductId = 0x100B,
            UsagePage = 0xFF01,
            Usage = 0x0001,
            InputReportLength = 65,
            OutputReportLength = 65,
            FeatureReportLength = 65,
            SerialNumber = "0123456789",
            Product = "MCHOSE A7 V2 Ultra+",
        };

        var id = new MchosePlugin().DeviceIdForTest(dongle);
        Assert.DoesNotContain(":k7:", id);
    }

    [Fact]
    public void ParsesZeroBatteryAsDisconnected()
    {
        Assert.True(MchoseK7UltraCodec.TryParse(
            Frame(0x3837, 0x4150, 0, 1, 0, 0), out var reading));
        Assert.False(reading.Connected);
        Assert.Equal(0, reading.Percent);
    }

    [Fact]
    public void RejectsBatteryAboveHundred()
        => Assert.False(MchoseK7UltraCodec.TryParse(
            Frame(0x3837, 0x4150, 0, 1, 101, 0), out _));

    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    public void UnknownConnectModeStaysUnknown(byte mode)
    {
        var frame = Frame(0x3837, 0x4150, 0, mode, 50, 0);
        Assert.True(MchoseK7UltraCodec.TryParse(frame, out var reading));
        Assert.True(reading.Connected);
        Assert.Equal(ConnectionKind.Unknown, reading.Connection);
    }

    [Fact]
    public void SameSerialMapsToSameDeviceId()
    {
        var first = Info(0xFF01, 0x0001, 21, "SN1", "path-primary");
        var second = Info(0xFF0B, 0x00C4, 21, "SN1", "path-secondary");

        var plugin = new MchosePlugin();

        Assert.Equal(plugin.DeviceIdForTest(first), plugin.DeviceIdForTest(second));
    }

    [Fact]
    public void CatalogContainsThreeRuntimeK7UltraIdentities()
    {
        foreach (var (vid, pid) in new[]
                 {
                     (0x3837, 0x1001), (0x3837, 0x4150),
                     (0x5253, 0x1021),
                 })
        {
            Assert.True(MchoseDeviceCatalog.TryGet((ushort)vid, (ushort)pid, out var entry));
            Assert.Equal("K7 Ultra", entry.Model);
            Assert.Equal(MchoseK7UltraCodec.ProtocolName, entry.Protocol);
            Assert.Equal(CapabilityState.Supported, entry.Capabilities.Of(DeviceCapability.BatteryRead));
        }
        Assert.False(MchoseDeviceCatalog.TryGet(0x5253, 0x1020, out _));
    }

    private static byte[] Frame(ushort vid, ushort pid, uint firmware, byte flags,
        byte percent, byte charge)
        => Frame(vid, pid, firmware, flags, percent, charge, MchoseK7UltraCodec.ResponseLength);

    private static byte[] Frame(ushort vid, ushort pid, uint firmware, byte flags,
        byte percent, byte charge, int length)
    {
        var payload = new byte[11];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), vid);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), pid);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), firmware);
        payload[8] = flags;
        payload[9] = percent;
        payload[10] = charge;

        var frame = new byte[length];
        frame[0] = MchoseK7UltraCodec.ReportId;
        frame[1] = 0xF9;
        for (int i = 0; i < payload.Length && 2 + i < frame.Length; i++)
            frame[2 + i] = (byte)(payload[i] ^ 0xFF);
        return frame;
    }

    private static byte[] EchoFrame()
    {
        var echo = new byte[MchoseK7UltraCodec.ResponseLength];
        echo[0] = MchoseK7UltraCodec.ReportId;
        echo[1] = 0xF9;
        Array.Fill(echo, (byte)0xFF, 2, echo.Length - 2);
        return echo;
    }

    private static HidDeviceInfo Info(ushort page, ushort usage, ushort feature,
        string serial, string path)
        => new()
        {
            DevicePath = path,
            VendorId = 0x3837,
            ProductId = 0x4150,
            UsagePage = page,
            Usage = usage,
            FeatureReportLength = feature,
            SerialNumber = serial,
            Product = "MCHOSE K7 Ultra",
        };
}
