using VigilWatt.Core.Plugins.Atk;
using VigilWatt.Core.Plugins.Pulsar;
using VigilWatt.Core.Plugins.Vgn;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Pulsar / VGN y2 / ATK 的固定电量请求共用 17 字节构帧后仍逐字节一致。
/// 2026/12/21 21:45:00 20211
/// </summary>
public sealed class Vendor17FrameTests
{
    [Fact]
    public void ThreeBatteryQueries_AreByteIdentical()
    {
        var expected = Convert.FromHexString("0804000000000000000000000000000049");

        Assert.Equal(expected, PulsarCodec.BuildFrame(PulsarCodec.CmdPower));
        Assert.Equal(expected, VgnY2Codec.BuildCommand(VgnY2Codec.CmdBatteryLevel));
        Assert.Equal(expected, AtkCodec.BuildQuery());
    }

    [Fact]
    public void ReportIdAndPayloadChecksum_RemainCompatible()
    {
        var full = PulsarCodec.BuildFrame(0x04);
        var payload = full[1..];

        Assert.Equal(full[^1], AtkCodec.ChecksumValid(payload) ? payload[^1] : (byte)0);
        Assert.Equal(full[^1], VgnY2Codec.Checksum(payload));
        Assert.Equal(full[^1], PulsarCodec.Checksum(full));
    }
}
