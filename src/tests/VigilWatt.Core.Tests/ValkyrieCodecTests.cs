using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Aula;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Plugins.Valkyrie;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 瓦尔基里 VK99 真机推送帧、认领判据与 GANSS 互斥的回归用例。
/// 2026/10/25 12:00:00 xliu
/// 2026/12/26 15:00:00 Codex 区分有线、未知型号和实测接收器。
/// </summary>
public sealed class ValkyrieCodecTests
{
    private const string Vk99Product = "VK99Pro Wireless Receiver";
    private const string Mi03Path = @"\\?\hid#vid_05ac&pid_024f&mi_03#8&81610f5&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    /// <summary>真机 100% 推送帧（2026-10-25 实测，含 report ID 前缀 0x00）。</summary>
    private static byte[] Push100 =>
        Convert.FromHexString("0020010064" + new string('0', 54) + "85");

    /// <summary>构造任意电量的推送帧（与真机帧同构：头 20 01 00、[3]=电量、尾字节 = 前 32 字节之和）。</summary>
    private static byte[] Push(int percent)
    {
        var frame = new byte[33];
        frame[1] = 0x20;
        frame[2] = 0x01;
        frame[4] = (byte)percent;
        int sum = 0;
        for (int i = 0; i < 32; i++) sum += frame[i];
        frame[32] = (byte)sum;
        return frame;
    }

    [Fact]
    public void V1_真机推送帧解析出100()
    {
        // 帧解析复用 GanssCodec（同族协议）：33 字节含 0 号 report ID 前缀
        Assert.True(GanssCodec.TryParse(Push100, out int percent));
        Assert.Equal(100, percent);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(99)]
    public void V2_合成推送帧解析出对应电量(int percent)
    {
        Assert.True(GanssCodec.TryParse(Push(percent), out int parsed));
        Assert.Equal(percent, parsed);
    }

    [Fact]
    public void V3_零电量推送被拒绝_疑似休眠占位()
    {
        // GANSS 文档 §3：键盘休眠/关机时接收器可能回 0，协议层一律丢弃（与本机观察一致：入睡后直接静默）
        Assert.False(GanssCodec.TryParse(Push(0), out _));
    }

    [Fact]
    public void V4_校验和不符被拒绝()
    {
        var frame = Push(90);
        frame[32] ^= 0xFF;
        Assert.False(GanssCodec.TryParse(frame, out _));
    }

    [Fact]
    public void V5_命令头不符被拒绝()
    {
        var frame = Push(90);
        frame[1] = 0x21;   // 不是 0x20 电量命令
        Assert.False(GanssCodec.TryParse(frame, out _));
    }

    [Fact]
    public void V6_真机产品名加完整指纹可认领()
    {
        Assert.True(ValkyrieCodec.IsSupportedInterface(
            ValkyrieCodec.VendorId, ValkyrieCodec.Vk99Pid, Vk99Product,
            0xFF60, 0x0061, 33, 33, 0));
    }

    [Theory]
    [InlineData("Valkyrie-99pro")]
    [InlineData("valkyrie vk99")]
    [InlineData("VK99 Other")]
    public void UnverifiedVariantsCannotTriggerEitherPlugin(string product)
    {
        Assert.False(ValkyrieCodec.IsSupportedInterface(0x05AC, 0x024F, product, 0xFF60, 0x61, 33, 33, 0));
        Assert.False(GanssCodec.IsSupportedInterface(0x05AC, 0x024F, Mi03Path, product, 0xFF60, 0x61, 33, 33, 0));
    }

    [Theory]
    [InlineData("")]                       // 名字缺失：宁可认领失败，不冒认同指纹的其它品牌
    [InlineData("2.4G Wireless Receiver")] // 通用串同样不含品牌名
    [InlineData("GANSS GS3104T-Pro")]      // 别家品牌
    public void V7_产品名不含品牌不认领(string product)
    {
        Assert.False(ValkyrieCodec.IsSupportedInterface(
            ValkyrieCodec.VendorId, ValkyrieCodec.Vk99Pid, product,
            0xFF60, 0x0061, 33, 33, 0));
    }

    [Theory]
    [InlineData(0x05AC, 0x024F, 0xFF00, 0x0061, 33, 33, 0)]   // usage page 不符
    [InlineData(0x05AC, 0x024F, 0xFF60, 0x0002, 33, 33, 0)]   // usage 不符
    [InlineData(0x05AC, 0x024F, 0xFF60, 0x0061, 65, 65, 0)]   // 65B 是 RGB/配置通道（mi_04），不碰
    [InlineData(0x05AC, 0x024F, 0xFF60, 0x0061, 33, 33, 1)]   // report ID 非 0
    [InlineData(0x3554, 0xFA09, 0xFF60, 0x0061, 33, 33, 0)]   // 别的 VID
    public void V8_指纹任一不符不认领(ushort vid, ushort pid, ushort page, ushort usage, int inLen, int outLen, byte reportId)
    {
        Assert.False(ValkyrieCodec.IsSupportedInterface(
            vid, pid, Vk99Product, page, usage, (ushort)inLen, (ushort)outLen, reportId));
    }

    [Theory]
    [InlineData(Vk99Product, "Valkyrie")]
    [InlineData("vk99pro wireless receiver", "Valkyrie")]
    [InlineData("GS3108T-PRO 2.4G", "Ganss")]
    [InlineData("GANSS GS3104T-Pro", "Ganss")]
    [InlineData("F108Pro Dongle", "Ganss")]
    [InlineData("F99 MAX Dongle", "Aula")]
    public void SharedInterfaceHasOnlyOneOwner(string product, string owner)
    {
        var info = new HidDeviceInfo
        {
            DevicePath = Mi03Path, Product = product, VendorId = 0x05AC, ProductId = 0x024F,
            UsagePage = 0xFF60, Usage = 0x0061, InputReportLength = 33, OutputReportLength = 33,
            OutputReportId = 0,
        };
        var candidates = new ValkyriePlugin().GetOwnershipCandidates(info)
            .Concat(new GanssPlugin().GetOwnershipCandidates(info))
            .Concat(new AulaPlugin().GetOwnershipCandidates(info));
        Assert.Equal(owner, Assert.Single(candidates).PluginName);
    }

    [Fact]
    public void V9_GANSS不再误认领VK99()
    {
        // 回归守卫：VK99 实测落在 mi_03 且五条接口判据与 GANSS 逐条一致，
        // 即使 VK99 插件未开启，GANSS 也必须让出该接口。
        Assert.False(GanssCodec.IsSupportedInterface(
            GanssCodec.VendorId, GanssCodec.ProductId, Mi03Path, Vk99Product,
            0xFF60, 0x0061, 33, 33, 0));
    }

    [Fact]
    public void V10_GANSS自己的设备不受排除影响()
    {
        Assert.True(GanssCodec.IsSupportedInterface(
            GanssCodec.VendorId, GanssCodec.ProductId, Mi03Path, "GANSS GS3104T-Pro",
            0xFF60, 0x0061, 33, 33, 0));
        // 产品名为通用串时 GANSS 仍按 mi_03 认领（VK99 排除只挡"名字像 VK99"的设备）
        Assert.True(GanssCodec.IsSupportedInterface(
            GanssCodec.VendorId, GanssCodec.ProductId, Mi03Path, "2.4G Wireless Receiver",
            0xFF60, 0x0061, 33, 33, 0));
    }
}
