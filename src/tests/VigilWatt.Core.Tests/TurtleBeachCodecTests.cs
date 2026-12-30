using System.Text;
using VigilWatt.Core.Plugins.TurtleBeach;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 乌龟海岸 RACE/SGSI 查询帧、报告碎片与电量键解析的回归用例。
/// 2026/10/25 03:30:00 xliu
/// 样本帧来自 2026-10-25 本机实测（真机应答流捕获），见 docs/hardware/brands/turtlebeach.md §3。
/// </summary>
public sealed class TurtleBeachCodecTests
{
    private const string Stealth600Product = "Stealth 600X Gen 3";

    /// <summary>真机 GSI 应答碎片（2026-10-25 实测，电量 92%）：报告 07 3B 00 + 59 字节载荷。</summary>
    private static byte[] RealGsiFragment =>
        Convert.FromHexString("073B00" + Convert.ToHexString(Encoding.ASCII.GetBytes(
            "\":\"0\",\"220\":\"My Headset\",\"230\":\"1\",\"240\":\"92\",\"250\":\"0\",\"26")));

    [Fact]
    public void T1_SGSI查询帧与真机发送逐字节一致()
    {
        var frame = TurtleBeachCodec.BuildSgsi(1);
        Assert.Equal(62, frame.Length);
        // 探针脚本同款帧（真机已验证可得到应答），按帧布局逐段拼出期望值：
        var expected = new byte[62];
        expected[0] = 0x06;
        expected[1] = 0x18; expected[2] = 0x00;
        expected[3] = 0x05; expected[4] = 0x5A;
        expected[5] = 0x14; expected[6] = 0x00;
        expected[7] = 0x02; expected[8] = 0x99;
        expected[9] = 0x48;
        expected[10] = 0x01;
        expected[11] = 0xFB; expected[12] = 0x00; expected[13] = 0x01;
        expected[21] = 0x61; expected[22] = 0x00;
        Encoding.ASCII.GetBytes("SGSI").CopyTo(expected, 23);
        Assert.Equal(expected, frame);
    }

    [Fact]
    public void T2_计数器大端递增且零不合法由调用方保证()
    {
        var frame = TurtleBeachCodec.BuildSgsi(0x1234);
        Assert.Equal(0x12, frame[12]);
        Assert.Equal(0x34, frame[13]);
        // RACE 头部不受计数器影响
        Assert.Equal(0x05, frame[3]);
        Assert.Equal(0x5A, frame[4]);
    }

    [Fact]
    public void T3_真机应答碎片解析出92且未充电()
    {
        var payload = TurtleBeachCodec.PayloadOf(RealGsiFragment);
        Assert.Equal(59, payload.Length);

        var acc = payload.ToArray();
        Assert.True(TurtleBeachCodec.TryParseBattery(acc, out int percent, out bool charging));
        Assert.Equal(92, percent);
        Assert.False(charging);
    }

    [Fact]
    public void T4_充电标志250为1时判充电()
    {
        var acc = Encoding.ASCII.GetBytes("{\"OR\":\"GSI\",\"KVP\":{\"240\":\"55\",\"250\":\"1\"}}");
        Assert.True(TurtleBeachCodec.TryParseBattery(acc, out int percent, out bool charging));
        Assert.Equal(55, percent);
        Assert.True(charging);
    }

    [Fact]
    public void T5_多次出现取最新读数()
    {
        var acc = Encoding.ASCII.GetBytes(
            "\"240\":\"92\",\"250\":\"0\"}…(上一轮)…\"240\":\"88\",\"250\":\"0\"}}");
        Assert.True(TurtleBeachCodec.TryParseBattery(acc, out int percent, out _));
        Assert.Equal(88, percent);
    }

    [Theory]
    [InlineData("\"1240\":\"70\"")]     // 前导引号锚定："1240" 不是 "240"
    [InlineData("\"24\":\"70\"")]
    [InlineData("{\"OR\":\"GSI\"}")]    // 没有 240
    [InlineData("\"240\":\"0\"")]       // 0 与休眠占位无法区分，不采信
    [InlineData("\"240\":\"101\"")]
    [InlineData("\"240\":\"abc\"")]
    [InlineData("\"240\":\"\"")]
    public void T6_无效或缺电量的流不解析(string stream)
    {
        Assert.False(TurtleBeachCodec.TryParseBattery(
            Encoding.ASCII.GetBytes(stream), out _, out _));
    }

    [Fact]
    public void T7_短有效长度报告只取声明的字节数()
    {
        // 真机实测形态：07 0E 00 + 14 字节有效载荷 + 后续垃圾（下一帧残留）
        var report = new byte[62];
        report[0] = 0x07;
        report[1] = 0x0E;
        report[2] = 0x00;
        var body = Encoding.ASCII.GetBytes("\",\"2c0\":\"50\"}}");
        body.CopyTo(report, 3);
        report[3 + body.Length] = 0xAA;   // 垃圾字节
        var payload = TurtleBeachCodec.PayloadOf(report);
        Assert.Equal(14, payload.Length);
        Assert.Equal((byte)'}', payload[^1]);
    }

    [Fact]
    public void T8_零有效长度取整段载荷()
    {
        var report = new byte[62];
        report[0] = 0x07;
        Assert.Equal(59, TurtleBeachCodec.PayloadOf(report).Length);
    }

    [Fact]
    public void T9_非本协议报告不产出载荷()
    {
        Assert.True(TurtleBeachCodec.PayloadOf(new byte[] { 0x06, 0x00, 0x00, 0x05 }).IsEmpty);
        Assert.True(TurtleBeachCodec.PayloadOf(new byte[] { 0x07, 0x00 }).IsEmpty);
    }

    [Fact]
    public void T10_真机指纹可认领()
    {
        Assert.True(TurtleBeachCodec.IsSupportedInterface(
            TurtleBeachCodec.VendorId, TurtleBeachCodec.Stealth600Gen3Pid,
            0xFF13, 0x0001, 62, 62, 0x06));
    }

    [Theory]
    [InlineData(0x10F5, 0x2275, 0x000C, 0x0001, 62, 62, 0x06)]   // 消费者键集合不碰
    [InlineData(0x10F5, 0x2275, 0xFF13, 0x0001, 65, 65, 0x06)]   // 长度不符
    [InlineData(0x10F5, 0x2275, 0xFF13, 0x0001, 62, 62, 0x07)]   // 输出 report ID 不符
    [InlineData(0x10F5, 0x2276, 0xFF13, 0x0001, 62, 62, 0x06)]   // 其它型号 PID 未验证
    [InlineData(0x3554, 0xFA09, 0xFF13, 0x0001, 62, 62, 0x06)]   // 别的 VID
    public void T11_指纹任一不符不认领(ushort vid, ushort pid, ushort page, ushort usage, int inLen, int outLen, byte rid)
    {
        Assert.False(TurtleBeachCodec.IsSupportedInterface(
            vid, pid, page, usage, (ushort)inLen, (ushort)outLen, rid));
    }
}
