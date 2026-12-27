using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Ausdom;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： AusdomCodec —— 阿斯盾 G04 接收器 report 0x0A 状态帧的纯解析。
/// 2026/10/31 22:50:34 Zen
/// 2026/12/26 15:00:00 Codex 隐去信息帧地址，补接口判据。
/// </summary>
public class AusdomCodecTests
{
    /// <summary>把前导字节（hex）补零到 64 字节，构造真机同形的 report 0x0A 帧。避免手写 128 位 hex 串错位。</summary>
    private static byte[] Frame(string prefixHex)
    {
        var frame = new byte[64];
        var prefix = Convert.FromHexString(prefixHex);
        Array.Copy(prefix, frame, prefix.Length);
        return frame;
    }

    /// <summary>真机（tsMono 11447）：正常短帧，94%，byte6=0x00（活动标志，非充电位）。</summary>
    private static readonly byte[] Short94 = Frame("0A1205C45E");

    /// <summary>真机（tsMono 68705）：正常短帧，95%，byte6=0x00（活动标志，非充电位）。</summary>
    private static readonly byte[] Short95 = Frame("0A1205C45F");

    /// <summary>短帧 C4，91%，byte6=0x01（活动标志，非充电位）。</summary>
    private static readonly byte[] C4Active = Frame("0A1205C45B0001");

    /// <summary>短帧 C4，93%，byte6=0x00（活动标志，非充电位）。</summary>
    private static readonly byte[] C4Idle = Frame("0A1205C45D0000");

    /// <summary>真机（tsMono 28249）：长帧 C6，B4=0/B5=0x02/B6=94。</summary>
    private static readonly byte[] Long94 = Frame("0A1205C600025E");

    /// <summary>真机（tsMono 83543）：长帧 C6，B4=0/B5=0x02/B6=95。</summary>
    private static readonly byte[] Long95 = Frame("0A1205C600025F");

    /// <summary>真机（tsMono 68162）：短帧 C6，B4=0x01（非电池子消息，应忽略）。</summary>
    private static readonly byte[] SubC6 = Frame("0A1205C601");

    /// <summary>真机（tsMono 28249）：短帧 C7，B4=0x00（非电池子消息，应忽略）。</summary>
    private static readonly byte[] SubC7 = Frame("0A1205C700");

    /// <summary>真机（tsMono 94216）：B2=0x02 关机/子帧，不报电量（应忽略）。</summary>
    private static readonly byte[] PowerOff = Frame("0A1202C300");

    /// <summary>真机（tsMono 42037）：0x13 info 帧（MAC@B5-B10 + 电量@B18=94），空闲周期心拍。</summary>
    private static readonly byte[] InfoFrame = Frame("0A13370005000000000000150215020201005E");

    /// <summary>真机（tsMono 42241）：0x14 空帧（应忽略）。</summary>
    private static readonly byte[] EmptyFrame = Frame("0A140300");

    private static byte[] WithByte(byte[] frame, int index, byte value)
    {
        var copy = (byte[])frame.Clone();
        copy[index] = value;
        return copy;
    }

    [Fact]
    public void A1_短帧解析出94()
    {
        var r = AusdomCodec.TryParse(Short94);
        Assert.Equal(94, r!.Value.Percent);
        // 充电态一律 Unknown（byte6 是活动标志，非充电位）。
        Assert.Equal(ChargingState.Unknown, r.Value.Charging);
    }

    [Fact]
    public void A2_短帧解析出95()
    {
        var r = AusdomCodec.TryParse(Short95);
        Assert.Equal(95, r!.Value.Percent);
    }

    [Fact]
    public void A3_长帧C6解析出94()
    {
        var r = AusdomCodec.TryParse(Long94);
        Assert.Equal(94, r!.Value.Percent);
    }

    [Fact]
    public void A4_长帧C6解析出95()
    {
        var r = AusdomCodec.TryParse(Long95);
        Assert.Equal(95, r!.Value.Percent);
    }

    [Fact]
    public void A5_短帧C6子消息B4为1_忽略()
        => Assert.Null(AusdomCodec.TryParse(SubC6));

    [Fact]
    public void A6_短帧C7子消息B4为0_忽略()
        => Assert.Null(AusdomCodec.TryParse(SubC7));

    [Fact]
    public void A7_关机子帧B2为2_忽略()
        => Assert.Null(AusdomCodec.TryParse(PowerOff));

    [Fact]
    public void A8_info帧0x13_解析电量B18为94()
    {
        var r = AusdomCodec.TryParse(InfoFrame);
        Assert.Equal(94, r!.Value.Percent);
        Assert.Equal(ChargingState.Unknown, r.Value.Charging);
    }

    [Fact]
    public void A9_空帧0x14_忽略()
        => Assert.Null(AusdomCodec.TryParse(EmptyFrame));

    [Fact]
    public void A10_非0x0A_reportId_忽略()
    {
        var other = WithByte(Short94, 0, 0x13);
        Assert.Null(AusdomCodec.TryParse(other));
    }

    [Fact]
    public void A11_长度不足_忽略()
    {
        var shortFrame = new byte[6];
        shortFrame[0] = 0x0A;
        Assert.Null(AusdomCodec.TryParse(shortFrame));
    }

    [Fact]
    public void A12_电量越界_忽略()
    {
        var over = WithByte(Short94, 4, 101);
        Assert.Null(AusdomCodec.TryParse(over));
    }

    [Fact]
    public void A13_关机瞬间相邻帧_电量不串入()
    {
        // 关机帧（0x02）前后紧挨着正常帧：解析器对每个帧独立判断，不会把关机态误当电量。
        Assert.Null(AusdomCodec.TryParse(PowerOff));
        Assert.Equal(95, AusdomCodec.TryParse(Short95)!.Value.Percent);
    }

    [Fact]
    public void A14_短帧C4_byte6为活动标志_充电态Unknown()
    {
        // 20261128 低电量复采：byte6 随「操作设备」在 00↔01 间翻转，与插拔电无关；拔电后仍长期 00。
        // 故它不是充电位，充电态一律 Unknown（无论 byte6 是 0x00 还是 0x01）。
        Assert.Equal(ChargingState.Unknown, AusdomCodec.TryParse(C4Active)!.Value.Charging);
        Assert.Equal(ChargingState.Unknown, AusdomCodec.TryParse(C4Idle)!.Value.Charging);

        // 长帧 C6 的 byte6 是电量而非充电位，无可靠充电信息，保持 Unknown。
        Assert.Equal(ChargingState.Unknown, AusdomCodec.TryParse(Long94)!.Value.Charging);
        Assert.Equal(ChargingState.Unknown, AusdomCodec.TryParse(Long95)!.Value.Charging);
    }

    [Fact]
    public void A15_info帧电量越界_忽略()
    {
        // 信息帧 B18 越界（如 0 / 101）不应被当作电量。
        var over = WithByte(InfoFrame, 18, 101);
        Assert.Null(AusdomCodec.TryParse(over));
        var zero = WithByte(InfoFrame, 18, 0);
        Assert.Null(AusdomCodec.TryParse(zero));
    }

    [Fact]
    public void A16_info帧长度不足18_忽略()
    {
        var shortInfo = new byte[18];
        shortInfo[0] = 0x0A;
        shortInfo[1] = 0x13;
        Assert.Null(AusdomCodec.TryParse(shortInfo));
    }

    [Fact]
    public void A17_短帧C4_byte6任意值_充电态仍Unknown()
    {
        // byte6 是活动标志（仅观察到 0x00/0x01），无论如何都影响不到充电态，电量照常解析。
        var weird = WithByte(C4Active, 6, 0x7F);
        var r = AusdomCodec.TryParse(weird);
        Assert.Equal(91, r!.Value.Percent);
        Assert.Equal(ChargingState.Unknown, r.Value.Charging);
    }

    [Fact]
    public void A18_信息帧_充电态Unknown()
    {
        // 信息帧 0x13 只报电量（B18），无充电位，保持 Unknown。
        var r = AusdomCodec.TryParse(InfoFrame);
        Assert.Equal(94, r!.Value.Percent);
        Assert.Equal(ChargingState.Unknown, r.Value.Charging);
    }

    [Theory]
    [InlineData(0xFF9D, "G04 Ultra")]
    [InlineData(0xFF9C, "G04 Ultra")]
    [InlineData(0xFF9B, "G04 Pro")]
    [InlineData(0xFF9A, "G04 Pro")]
    [InlineData(0xFF93, "G04 AIR")]
    [InlineData(0xFF92, "G04 AIR")]
    [InlineData(0xFF9E, null)]
    public void CatalogMatchesAhub(ushort pid, string? model)
        => Assert.Equal(model, AusdomCodec.Model(pid));

    [Theory]
    [InlineData(0x363C, 0xFF9D, 0xFFA0, 2, 64, true)]
    [InlineData(0x363C, 0xFF9D, 0xFFA0, 2, 63, false)]
    [InlineData(0x363C, 0xFF9D, 0xFFA0, 1, 64, false)]
    [InlineData(0x363C, 0xFF9D, 0xFFB1, 2, 64, false)]
    [InlineData(0x363C, 0xFF9E, 0xFFA0, 2, 64, false)]
    [InlineData(0x363D, 0xFF9D, 0xFFA0, 2, 64, false)]
    public void OnlyKnownCollectionsMatch(ushort vid, ushort pid, ushort page, ushort usage, ushort size, bool matches)
        => Assert.Equal(matches, AusdomCodec.Matches(new HidDeviceInfo
        {
            DevicePath = "test", VendorId = vid, ProductId = pid,
            UsagePage = page, Usage = usage, InputReportLength = size,
        }));
}
