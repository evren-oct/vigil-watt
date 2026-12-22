using System.Buffers.Binary;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： keyboard-v3 的 0x0900 身份/电量/充电/连接解析；flags 未定时不得发帧。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseKeyboardV3Tests
{
    [Fact]
    public void GlobalSpecFlagsStayNullBecauseFlagsLivePerModel()
        => Assert.Null(MchoseKeyboardV3Spec.Instance.Flags);

    [Fact]
    public void PerModelFlagsComeFromContributorCaptures()
    {
        Assert.Equal((byte?)0x03, MchoseIdentityLedger.Model("mchose:g87-v3")?.KeyboardV3Flags);
        Assert.Equal((byte?)0x01, MchoseIdentityLedger.Model("mchose:g98-v3")?.KeyboardV3Flags);
        Assert.Null(MchoseIdentityLedger.Model("mchose:k87-v3")?.KeyboardV3Flags);
    }

    [Fact]
    public void BuildsChecksumForFlagsOneAndThree()
    {
        var mouse = Mchose0x4DFrame.Build(0x4D, 0x01, 0x0900, 0x01, 0);
        var keyboard = Mchose0x4DFrame.Build(0x4D, 0x01, 0x0900, 0x03, 0);
        Assert.Equal(0x08, mouse[8]);
        Assert.Equal(0x0A, keyboard[8]);
    }

    [Fact]
    public void ParsesG87V3Pr138Capture()
    {
        // PR #138: flags=3, seq=2, PID 0x2029, 89%, connect=2, charge=0.
        var frame = Capture("4D0103140009000237382920030200000010020059000CE400FFD6FF6E");
        Assert.True(MchoseKeyboardV3Handler.TryParse(frame, out var reading));
        Assert.Equal(0x2029, reading.ProductId);
        Assert.Equal(89, reading.Percent);
        Assert.Equal(ChargingState.Discharging, reading.Charging);
        Assert.Equal(ConnectionKind.Wireless24G, reading.Connection);
    }

    [Fact]
    public void ParsesG98V3Pr121Capture()
    {
        // PR #121: flags=1, seq=0, PID 0x2025, 92%, connect=2, charge=0.
        // 只保留 PR 中可确认的字段前缀，其余 HID 缓冲补零；0x4D 族不校验 checksum。
        var frame = Capture("4D010114000900003738252003020000001002005C000CE4");
        Assert.True(MchoseKeyboardV3Handler.TryParse(frame, out var reading));
        Assert.Equal(0x2025, reading.ProductId);
        Assert.Equal(92, reading.Percent);
        Assert.Equal(ChargingState.Discharging, reading.Charging);
        Assert.Equal(ConnectionKind.Wireless24G, reading.Connection);
    }

    [Fact]
    public void HandlerDoesNotWriteWithoutFlags()
    {
        var info = new HidDeviceInfo
        {
            DevicePath = "keyboard-v3-no-flags",
            VendorId = 0x3837,
            ProductId = 0x1015,
            UsagePage = 0xFF80,
            Usage = 0x0001,
            InputReportLength = 64,
            OutputReportLength = 64,
            OutputReportId = 0x4D,
        };
        using var stream = new FileStream(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 0, FileOptions.DeleteOnClose);
        using var handle = new HidDeviceHandle(info, stream);

        Assert.Null(new MchoseKeyboardV3Handler().TryQuery(handle, ActiveOperation.IdentityQuery));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void ParsesIdentityBatteryChargeAndConnection()
    {
        var frame = Frame(0x3837, 0x2029, connect: 2, charge: 3, percent: 92);
        Assert.True(MchoseKeyboardV3Handler.TryParse(frame, out var reading));
        Assert.Equal(0x3837, reading.VendorId);
        Assert.Equal(0x2029, reading.ProductId);
        Assert.Equal(92, reading.Percent);
        Assert.Equal(ChargingState.Charging, reading.Charging);
        Assert.Equal(ConnectionKind.Wireless24G, reading.Connection);
    }

    [Fact]
    public void ParsesPrefixedWindowsBuffer()
    {
        var frame = Frame(0x3837, 0x2025, connect: 1, charge: 0, percent: 80);
        var prefixed = new byte[frame.Length + 1];
        frame.CopyTo(prefixed, 1);
        Assert.True(MchoseKeyboardV3Handler.TryParse(prefixed, out var reading));
        Assert.Equal(0x2025, reading.ProductId);
        Assert.Equal(ConnectionKind.Wired, reading.Connection);
        Assert.Equal(ChargingState.Discharging, reading.Charging);
    }

    [Theory]
    [InlineData(0, ChargingState.Discharging)]
    [InlineData(2, ChargingState.Unknown)]
    [InlineData(3, ChargingState.Charging)]
    [InlineData(4, ChargingState.Full)]
    public void ChargeMapCoversKnownCodes(byte code, ChargingState expected)
    {
        var frame = Frame(0x3837, 0x2023, connect: 2, charge: code, percent: 50);
        Assert.True(MchoseKeyboardV3Handler.TryParse(frame, out var reading));
        Assert.Equal(expected, reading.Charging);
    }

    [Fact]
    public void HundredPercentDischargingResolvesFull()
    {
        var frame = Frame(0x3837, 0x2023, connect: 2, charge: 0, percent: 100);
        Assert.True(MchoseKeyboardV3Handler.TryParse(frame, out var reading));
        Assert.Equal(ChargingState.Full, reading.Charging);
    }

    [Theory]
    [InlineData(0, 50)]
    [InlineData(0x2029, 0)]
    [InlineData(0x2029, 101)]
    public void RejectsZeroIdentityOrOutOfRangePercent(ushort pid, int percent)
    {
        var frame = Frame(0x3837, pid, connect: 2, charge: 0, percent: percent);
        Assert.False(MchoseKeyboardV3Handler.TryParse(frame, out _));
    }

    [Fact]
    public void RejectsTruncatedPayload()
    {
        var payload = new byte[13];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), 0x3837);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), 0x2029);
        var frame = Mchose0x4DFrame.Build(MchoseKeyboardV3Spec.Instance.ReportId,
            MchoseKeyboardV3Spec.Instance.Version, MchoseKeyboardV3Spec.Instance.IdentityCommand,
            0x01, 0, payload);
        Assert.False(MchoseKeyboardV3Handler.TryParse(frame, out _));
    }

    private static byte[] Frame(ushort vid, ushort pid, byte connect, byte charge, int percent)
    {
        var payload = new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0, 2), vid);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), pid);
        payload[10] = connect;
        payload[11] = charge;
        payload[12] = (byte)percent;
        return Mchose0x4DFrame.Build(MchoseKeyboardV3Spec.Instance.ReportId,
            MchoseKeyboardV3Spec.Instance.Version, MchoseKeyboardV3Spec.Instance.IdentityCommand,
            0x01, 0, payload);
    }

    private static byte[] Capture(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        var frame = new byte[64];
        bytes.CopyTo(frame, 0);
        return frame;
    }
}
