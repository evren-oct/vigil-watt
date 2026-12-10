using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： MchoseG87V3Codec —— 0x0900 帧构造、回显跳过与设备信息解析。
/// 2026/11/27 23:15:00 Leejangho
/// 样本帧取自 M HUB 前端 WebHID 实测（3837:1015，FF80 通道），见 docs/hardware/brands/mchose.md。
/// </summary>
public sealed class MchoseG87V3CodecTests
{
    /// <summary>真机应答：连接=2、充电=0、电量=0x59(89)、模式=0，尾部 0x6E 是校验。</summary>
    private static readonly byte[] DeviceInfoReply = Convert.FromHexString(
        "4D01031400090002373829200302000000100200" + "59000CE400FFD6FF" + "6E" +
        new string('0', (64 - 30) * 2));

    [Fact]
    public void Query_frame_matches_official_layout()
    {
        var frame = MchoseG87V3Codec.BuildDeviceInfoQuery(2);
        Assert.Equal(64, frame.Length);
        // flags 必须是 0x03（K7 那代才是 0x01），校验 = XOR([2..7])
        Assert.Equal("4D0103000009000208", Convert.ToHexString(frame[..9]));
    }

    [Fact]
    public void Query_frame_checksum_covers_flags_to_sequence()
    {
        foreach (byte seq in new byte[] { 0, 1, 0x7F, 0xFF })
        {
            var frame = MchoseG87V3Codec.BuildDeviceInfoQuery(seq);
            byte xor = 0;
            for (int i = 2; i <= 7; i++) xor ^= frame[i];
            Assert.Equal(xor, frame[8]);
        }
    }

    [Fact]
    public void Parse_reads_battery_charge_and_connect_state()
    {
        Assert.True(MchoseG87V3Codec.TryParseDeviceInfo(DeviceInfoReply,
            out int percent, out var charging, out int connect));
        Assert.Equal(89, percent);
        Assert.Equal(2, connect);                      // 2 = 2.4G 已连接
        Assert.Equal(ChargingState.Discharging, charging);  // 应答里充电位是 0
    }

    [Fact]
    public void Parse_maps_charge_codes()
    {
        foreach (var (code, expected) in new (byte, ChargingState)[]
                 {
                     (3, ChargingState.Charging),
                     (4, ChargingState.Full),
                     (2, ChargingState.Discharging),
                     (0, ChargingState.Discharging),
                     (9, ChargingState.Unknown),
                 })
        {
            var frame = (byte[])DeviceInfoReply.Clone();
            frame[8 + 11] = code;
            Assert.True(MchoseG87V3Codec.TryParseDeviceInfo(frame, out _, out var charging, out _));
            Assert.Equal(expected, charging);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(0xFF)]
    public void Parse_rejects_implausible_battery(byte battery)
    {
        var frame = (byte[])DeviceInfoReply.Clone();
        frame[8 + 12] = battery;
        Assert.False(MchoseG87V3Codec.TryParseDeviceInfo(frame, out _, out _, out _));
    }

    [Fact]
    public void Parse_rejects_frame_for_other_command()
    {
        var frame = (byte[])DeviceInfoReply.Clone();
        frame[4] = 0x01;   // 0x0901 固件版本
        Assert.False(MchoseG87V3Codec.TryParseDeviceInfo(frame, out _, out _, out _));
    }

    [Fact]
    public void Interface_match_requires_full_fingerprint()
    {
        Assert.True(MchoseG87V3Codec.IsSupportedInterface(0x3837, 0x1015, 0xFF80, 0x0001, 64, 64));
        Assert.False(MchoseG87V3Codec.IsSupportedInterface(0x3837, 0x1018, 0xFF80, 0x0001, 64, 64));
        Assert.False(MchoseG87V3Codec.IsSupportedInterface(0x3837, 0x1015, 0xFF81, 0x0001, 64, 64));
        Assert.False(MchoseG87V3Codec.IsSupportedInterface(0x3837, 0x1015, 0xFF80, 0x0001, 20, 20));
    }

    [Fact]
    public void LooksLikeReply_accepts_frames_with_or_without_report_id_prefix()
    {
        Assert.True(MchoseG87V3Codec.LooksLikeReply(DeviceInfoReply));

        var prefixed = new byte[64];
        Array.Copy(DeviceInfoReply, 0, prefixed, 1, 63);
        Assert.True(MchoseG87V3Codec.LooksLikeReply(prefixed));

        Assert.False(MchoseG87V3Codec.LooksLikeReply(new byte[] { 0x13, 0x05, 0x01 }));
    }
}
