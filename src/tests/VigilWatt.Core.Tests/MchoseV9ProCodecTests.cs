using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： V9 Pro 官方抓包与接口隔离的回归测试。
/// 2026/10/19 20:45:00 xliu
/// </summary>
public sealed class MchoseV9ProCodecTests
{
    private const string Path = @"\\?\hid#vid_291d&pid_385d&mi_00&col05#test";

    [Fact]
    public void QueryExactlyMatchesOfficialCapture()
    {
        var expected = Convert.FromHexString("55650100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000");
        Assert.Equal(expected, MchoseV9ProCodec.CreateQuery());
    }

    [Fact]
    public void CapturedResponseMatchesOfficial100Percent()
    {
        var response = Convert.FromHexString("55656402000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000");
        Assert.True(MchoseV9ProCodec.TryParse(response, out int percent));
        Assert.Equal(100, percent);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    [InlineData(0, false)]
    [InlineData(101, false)]
    [InlineData(255, false)]
    public void InvalidPercentIsRejected(int value, bool accepted)
    {
        var response = Response();
        response[2] = (byte)value;
        Assert.Equal(accepted, MchoseV9ProCodec.TryParse(response, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(63)]
    [InlineData(65)]
    [InlineData(128)]
    public void WrongLengthIsRejected(int length)
        => Assert.False(MchoseV9ProCodec.TryParse(new byte[length], out _));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WrongSignatureIsRejected(int index)
    {
        var response = Response();
        response[index] ^= 1;
        Assert.False(MchoseV9ProCodec.TryParse(response, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(255)]
    public void UnknownStatusDoesNotChangeBattery(int flag)
    {
        var response = Response();
        response[3] = (byte)flag;
        Assert.True(MchoseV9ProCodec.TryParse(response, out int percent));
        Assert.Equal(100, percent);
    }

    /// <summary>有的接收器会把主机写入回显到输入队列，查询帧本身能解析成 1%，不能当真。</summary>
    [Fact]
    public void EchoOfOwnQueryIsRejected()
        => Assert.False(MchoseV9ProCodec.TryParse(MchoseV9ProCodec.CreateQuery(), out _));

    /// <summary>多一个前置零字节的 65 字节报文（GANSS 那种布局）不是本协议。</summary>
    [Fact]
    public void ReportWithLeadingZeroIsRejected()
        => Assert.False(MchoseV9ProCodec.TryParse(new byte[] { 0 }.Concat(Response()).ToArray(), out _));

    private static byte[] Response()
    {
        var response = new byte[64];
        response[0] = 0x55;
        response[1] = 0x65;
        response[2] = 100;
        response[3] = 2;
        return response;
    }
}
