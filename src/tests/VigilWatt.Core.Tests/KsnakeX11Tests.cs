using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Ksnake;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能：验证 X11 的查询接口、实测应答与品牌授权边界。
/// 2026/12/26 15:00:00 Codex，样本来自 CCUTlsj 的 PR #108。
/// </summary>
public sealed class KsnakeX11Tests
{
    private static HidDeviceInfo Info(string mi = "mi_02", string product = "USB Receiver",
        ushort page = 0xFF01, ushort usage = 0x0010, ushort input = 65, ushort output = 65,
        byte? reportId = 0, ushort pid = 0x2255) => new()
    {
        DevicePath = $@"\\?\hid#vid_a8a5&pid_{pid:x4}&{mi}#test",
        VendorId = 0xA8A5, ProductId = pid, Product = product, UsagePage = page, Usage = usage,
        InputReportLength = input, OutputReportLength = output, OutputReportId = reportId,
    };

    [Fact]
    public void OnlyCommandCollectionIsEligible()
    {
        Assert.True(KsnakeX11Codec.Matches(Info()));
        Assert.Single(new KsnakePlugin().GetOwnershipCandidates(Info()));
        Assert.False(MchoseIdentityResolver.Default.Resolve(Info()).Claimable);
        Assert.False(KsnakeX11Codec.Matches(Info(mi: "mi_01")));
        Assert.False(KsnakeX11Codec.Matches(Info(mi: "mi_02&col01")));
        Assert.False(KsnakeX11Codec.Matches(Info(product: "")));
        Assert.False(KsnakeX11Codec.Matches(Info(product: "Other Receiver")));
        Assert.False(KsnakeX11Codec.Matches(Info(page: 0xFF06, usage: 2, input: 64, output: 64)));
        Assert.False(KsnakeX11Codec.Matches(Info(page: 0xFF05, usage: 2, input: 64, output: 0)));
        Assert.False(KsnakeX11Codec.Matches(Info(page: 0xFFA5, usage: 0x88, input: 2, output: 0)));
        Assert.False(KsnakeX11Codec.Matches(Info(output: 66)));
        Assert.False(KsnakeX11Codec.Matches(Info(pid: 0x2256)));
        Assert.False(KsnakeX11Codec.Matches(Info(reportId: null)));
        Assert.False(KsnakeX11Codec.Matches(Info(reportId: 1)));
    }

    [Fact]
    public void NewBrandsDefaultOffEvenWithMchoseEnabled()
    {
        var settings = new AppSettings();
        settings.PluginEnabled["Mchose"] = true;
        foreach (var name in new[] { "Ksnake", "Valkyrie", "Ausdom" })
            Assert.False(settings.PluginEnabled[name]);
        var query = MchoseGmouseCodec.CreateQuery();
        Assert.Equal(65, query.Length);
        Assert.Equal("005530A50B2E010101", Convert.ToHexString(query[..9]));
        Assert.All(query[9..], value => Assert.Equal((byte)0, value));
    }

    [Theory]
    [InlineData("AA30A50B0A0101015000", 80, ChargingState.Discharging)]
    [InlineData("00AA30A50B0A0101015101", 81, ChargingState.Charging)]
    public void CapturedResponses(string hex, int expected, ChargingState state)
    {
        var frame = new byte[65];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        var reading = KsnakeX11Codec.Decode(frame);
        Assert.Equal(expected, reading!.Value.Percent);
        Assert.Equal(state, reading.Value.Charging);
    }

    [Theory]
    [InlineData("AA30A50B0A0101005000")]
    [InlineData("AA30A50B0A0101010000")]
    [InlineData("AA30A50B0A0101016500")]
    [InlineData("AAFAA55B38010101D050")]
    [InlineData("01AA30A50B0A0101015000")]
    public void RejectsUnrelatedOrInvalidReplies(string hex)
    {
        var frame = new byte[65];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        Assert.Null(KsnakeX11Codec.Decode(frame));
        Assert.Null(KsnakeX11Codec.Decode(Convert.FromHexString("AA30A50B0A0101015000")));
    }
}
