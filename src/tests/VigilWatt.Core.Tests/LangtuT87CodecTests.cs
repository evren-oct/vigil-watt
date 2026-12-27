using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Aula;
using VigilWatt.Core.Plugins.Eweadn;
using VigilWatt.Core.Plugins.Langtu;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能：狼途 T87 身份、首包与升级授权回归测试。
/// 2026/11/17 16:40:00 meish
/// 2026/12/26 11:00:00 Codex 补共享接口与旧设置迁移用例。
/// </summary>
public sealed class LangtuT87CodecTests
{
    private const string Sample = "55101800000000004000000C450C06801601FFFF09000300021D000000000000";

    private static HidDeviceInfo Keyboard(string product = "Langtu T87-2.4G", string path = "mi_03",
        ushort size = 33, byte? report = 0) => new()
    {
        DevicePath = $@"\\?\hid#vid_0c45&pid_fefe&{path}#test", VendorId = 0x0C45, ProductId = 0xFEFE,
        UsagePage = 0xFF60, Usage = 0x61, InputReportLength = size, OutputReportLength = size,
        OutputReportId = report, Product = product,
    };

    [Fact]
    public void OnlyT87OwnsRecordedInterface()
    {
        var plugin = new LangtuT87Plugin();
        Assert.Single(plugin.GetOwnershipCandidates(Keyboard()));
        Assert.Empty(new LangtuT98Plugin().GetOwnershipCandidates(Keyboard()));
        Assert.Empty(new EweadnPlugin().GetOwnershipCandidates(Keyboard()));
        Assert.Null(AulaCatalog.Match(Keyboard()));
        foreach (var bad in new[] { Keyboard("X87"), Keyboard(""), Keyboard("Langtu T87"),
            Keyboard("AULA F87ProV2D Dongle"), Keyboard(path: "mi_04"), Keyboard(size: 65),
            Keyboard(path: "mi_04#mi_03"), Keyboard(report: null), Keyboard(report: 1) })
            Assert.Empty(plugin.GetOwnershipCandidates(bad));
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(Keyboard(), stream);
        handle.Authorize(_ => true);
        Assert.Null(LangtuT87Plugin.Query(handle));
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public void RequestAndCapturedFirstPage()
    {
        var frame = LangtuT87Codec.BuildInfoRequest();
        Assert.Equal(33, frame.Length);
        Assert.Equal("00AA1018", Convert.ToHexString(frame[..4]));
        Assert.All(frame[4..], value => Assert.Equal(0, value));
        var reply = Convert.FromHexString(Sample);
        Assert.Equal(29, LangtuT87Codec.Decode(reply)?.Percent);
        Assert.Equal(ChargingState.Discharging, LangtuT87Codec.Decode(reply)?.Charging);
        reply[26] = 1;
        Assert.Equal(ChargingState.Charging, LangtuT87Codec.Decode(reply)?.Charging);
        reply[26] = 7;
        Assert.Equal(ChargingState.Unknown, LangtuT87Codec.Decode(reply)?.Charging);
        Assert.Equal(29, LangtuT87Codec.Decode(Convert.FromHexString("00" + Sample))?.Percent);
        Assert.Null(LangtuT87Codec.Decode(reply[..26]));
        Assert.Null(LangtuT87Codec.Decode(new byte[33]));
    }

    [Theory]
    [InlineData(0, 0xAA)]
    [InlineData(1, 0)]
    [InlineData(2, 56)]
    [InlineData(12, 0)]
    [InlineData(14, 0)]
    [InlineData(25, 101)]
    public void BadHeaderIdentityOrLevelIsRejected(int offset, byte bad)
    {
        var reply = Convert.FromHexString(Sample);
        reply[offset] = bad;
        Assert.Null(LangtuT87Codec.Decode(reply));
    }

    [Fact]
    public void PassiveDefaultCannotAuthorizeActiveQueriesAfterUpgrade()
    {
        Assert.False(new AppSettings().PluginEnabled["Langtu"]);
        var old = JsonSerializer.Deserialize<AppSettings>(
            """{"PluginEnabled":{"Langtu":true,"Vgn":true}}""")!;
        Assert.False(old.PluginEnabled["Langtu"]);
        Assert.True(old.PluginEnabled["Vgn"]);
        old.PluginEnabled["Langtu"] = true;
        var saved = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!;
        Assert.True(saved.PluginEnabled["Langtu"]);
    }
}
