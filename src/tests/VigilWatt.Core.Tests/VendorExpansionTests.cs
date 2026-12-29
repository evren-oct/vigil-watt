using VigilWatt.Core.Plugins.Aula;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Eweadn;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.GameSir;
using VigilWatt.Core.Plugins.Darmoshark;
using VigilWatt.Core.Plugins.GWolves;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 厂商目录及合成报文回归，禁止访问设备。
/// 2026/12/29 10:00:00 Codex
/// </summary>
public sealed class VendorExpansionTests
{
    [Fact]
    public void RecordedUsbRouteRequiresExactCollection()
    {
        static byte[]? Match(bool usb = true, ushort pid = 0x3917, ushort usage = 1, int length = 65)
            => GWolvesReplay.MatchRecording(usb, 0x33E4, pid, 0xFFFF, usage, length, 0);
        Assert.Equal(GWolvesReplay.Request(0x3917), Match());
        Assert.Null(Match(false));
        Assert.Null(Match(pid: 0x3817));
        Assert.Null(Match(usage: 2));
        Assert.Null(Match(length: 64));
    }

    [Theory]
    [InlineData(0xFF31, "18", "18", 73, 2)]
    [InlineData(0xFF31, "12", "18", null, 1)]
    [InlineData(0xFF31, "18", "12", null, 2)]
    [InlineData(0xFF32, "18", "18", null, 0)]
    public void TelinkBinding(ushort receiver, string bond, string body, int? level, int sends)
    {
        int count = 0;
        var result = DarmosharkReplay.Read(receiver, _ => ++count <= 2,
            () => Convert.FromHexString((count == 1 ? $"5103008A24{bond}FF01" :
                $"510601008A24{body}FF00000049").PadRight(2002, '0')), () => null);
        Assert.Equal(level, result);
        Assert.Equal(sends, count);
    }

    [Theory]
    [InlineData(0x0723, "8C", "M3S Pro")]
    [InlineData(0x0723, "8E", "M3 Pro Max")]
    [InlineData(0x0725, "8C", "M3 Pro")]
    [InlineData(0x0734, "8C", "M3 Pro")]
    [InlineData(0x0725, "8E", null)]
    [InlineData(0x072D, "8C", null)]
    [InlineData(0x0723, "81", null)]
    public void NordicReceiver(ushort pid, string type, string? model)
    {
        var frame = Convert.FromHexString($"004100{type}01000049".PadRight(130, '0'));
        frame[^1] = unchecked((byte)(0xA1 - frame.Sum(b => b)));
        var result = DarmosharkReplay.ParseNordic(0x1915, pid, 0xFF0A, 1, frame);
        Assert.Equal(model, result?.Model);
        if (model != null) Assert.Equal(73, result?.Percent);
        Assert.Null(DarmosharkReplay.ParseNordic(0x1915, pid, 0xFF0A, 1, frame[..^1]));
        frame[^1]++;
        Assert.Null(DarmosharkReplay.ParseNordic(0x1915, pid, 0xFF0A, 1, frame));
    }

    [Fact]
    public void SuperNovaIsReplayOnly()
    {
        var info = new HidDeviceInfo { DevicePath = "test", VendorId = 0x3537, ProductId = 0x103E,
            UsagePage = 0xFFA0, Usage = 1, InputReportLength = 64, OutputReportLength = 32, OutputReportId = 7 };
        Assert.False(GameSirPlugin.Matches(info));
        var request = Convert.FromHexString("07030A01".PadRight(64, '0'));
        var reply = Convert.FromHexString("063F0A01".PadRight(128, '0'));
        Assert.Null(GameSirPlugin.ReplaySuperNova(info, request, reply));
        reply[13] = 81;
        Assert.Equal(81, GameSirPlugin.ReplaySuperNova(info, request, reply)?.Percent);
        reply[13] = 101;
        Assert.Null(GameSirPlugin.ReplaySuperNova(info, request, reply));
        reply[13] = 255;
        Assert.Equal(ChargingState.Charging, GameSirPlugin.ReplaySuperNova(info, request, reply)?.Charging);
        reply[2] = 0;
        Assert.Null(GameSirPlugin.ReplaySuperNova(info, request, reply));
    }

    [Theory]
    [InlineData("X87", "03", true)]
    [InlineData("2.4G Dongle", "03", true)]
    [InlineData("X87", "04", false)]
    [InlineData("Langtu T87-2.4G", "03", false)]
    [InlineData("GS3075T", "03", false)]
    [InlineData("AULA F87ProV2D Dongle", "03", false)]
    [InlineData("", "03", false)]
    public void X87SharedEndpoint(string product, string mi, bool ok)
    {
        var info = new HidDeviceInfo { DevicePath = $"HID#VID_0C45&PID_FEFE&MI_{mi}#test",
            VendorId = 0x0C45, ProductId = 0xFEFE, Product = product, UsagePage = 0xFF60, Usage = 97,
            InputReportLength = 33, OutputReportLength = 33, OutputReportId = 0 };
        var plugin = new EweadnPlugin();
        var request = new HidRequest(HidTransfer.Output, 0, 33, EweadnKeyboardCodec.BuildQuery());
        Assert.Equal(ok, plugin.AllowsRequest(info, ActiveOperation.BatteryRead, request));
        Assert.False(plugin.AllowsRequest(info, ActiveOperation.IdentityQuery, request));
        Assert.False(plugin.AllowsRequest(info, ActiveOperation.BatteryRead, request with { Length = 65 }));
    }

    [Theory]
    [InlineData("GANSS Unknown")]
    [InlineData("F108Pro V2 Dongle")]
    [InlineData("GS3104T clone")]
    public void SharedNameFragmentDoesNotAuthorize(string name)
        => Assert.False(GanssCodec.IsSupportedInterface(0x05AC, 0x024F, "MI_03", name, 0xFF60, 97, 33, 33, 0));

    [Fact]
    public void HeroCommandMustMatchOperation()
    {
        var info = new HidDeviceInfo { DevicePath = "test", VendorId = 0x372E, ProductId = 0x106C,
            UsagePage = 0xFF60, Usage = 97, InputReportLength = 20, OutputReportLength = 20, OutputReportId = 9 };
        var plugin = new AulaPlugin();
        foreach (bool identity in new[] { true, false })
        {
            var packet = identity ? AulaHero68Codec.CreateUuidQuery() : AulaHero68Codec.CreateBatteryQuery();
            var fragment = AulaHero68Codec.CreateFragment(packet.AsSpan(0, 14), 5, 1, 1);
            var request = new HidRequest(HidTransfer.Output, 9, 20, fragment);
            Assert.Equal(identity, plugin.AllowsRequest(info, ActiveOperation.IdentityQuery, request));
            Assert.Equal(!identity, plugin.AllowsRequest(info, ActiveOperation.BatteryRead, request));
            Assert.False(plugin.AllowsRequest(info, ActiveOperation.RateRead, request));
            Assert.False(request.IsOutput([]));
            Assert.False((request with { Id = 0 }).IsOutput(fragment));
            Assert.False((request with { Length = 19 }).IsOutput(fragment));
        }
    }

    [Fact]
    public void VgnCollectionRejectsAdditionalTokens()
    {
        var row = VigilWatt.Core.Plugins.Vgn.VgnRoutes.Find(0x3554, 0xF505)!;
        Assert.True(VigilWatt.Core.Plugins.Vgn.VgnRoutes.MatchesPath(row, "HID#VID_3554&PID_F505&MI_01&COL05#test"));
        Assert.False(VigilWatt.Core.Plugins.Vgn.VgnRoutes.MatchesPath(row, "HID#VID_3554&PID_F505&BTH&MI_01&COL05#test"));
    }

    [Fact]
    public void SonixIsExclusiveAndCommandSpecific()
    {
        static HidDeviceInfo Info(string product = "GS3075T 2.4G", string collection = "MI_03") => new()
        {
            DevicePath = $@"\\?\hid#vid_0c45&pid_fefe&{collection}#test", VendorId = 0x0C45,
            ProductId = 0xFEFE, Product = product, UsagePage = 0xFF60, Usage = 97,
            InputReportLength = 33, OutputReportLength = 33, OutputReportId = 0
        };
        var plugin = new GanssPlugin();
        var op = ActiveOperation.BatteryRead;
        var request = new HidRequest(HidTransfer.Output, 0, 33, Convert.FromHexString("00AA1018".PadRight(66, '0')));
        Assert.False(new VigilWatt.Core.Settings.AppSettings().PluginEnabled["Ganss"]);
        Assert.True(plugin.AllowsRequest(Info(), op, request));
        Assert.Empty(new EweadnPlugin().GetOwnershipCandidates(Info()));
        Assert.Empty(new AulaPlugin().GetOwnershipCandidates(Info()));
        Assert.False(plugin.AllowsRequest(Info(), ActiveOperation.IdentityQuery, request));
        Assert.False(plugin.AllowsRequest(Info(), op, request with { Data = GanssCodec.CreateQuery() }));
        Assert.False(plugin.AllowsRequest(Info(collection: "MI_04"), op, request));
        Assert.False(plugin.AllowsRequest(Info("2.4G Dongle"), op, request));
        Assert.False(plugin.AllowsRequest(Info("GS3075T 2.4G clone"), op, request));
    }

    [Theory]
    [InlineData(99, 0, ChargingState.Discharging)]
    [InlineData(100, 1, ChargingState.Full)]
    [InlineData(80, 1, ChargingState.Unknown)]
    [InlineData(80, 2, ChargingState.Charging)]
    [InlineData(80, 9, ChargingState.Unknown)]
    public void SonixLevels(byte level, byte state, ChargingState expected)
    {
        var frame = Convert.FromHexString("0055101800000000004000000C".PadRight(66, '0'));
        frame[26] = level;
        frame[27] = state;
        Assert.Equal(((int)level, expected), GanssSonix.Decode(frame)!.Value);
        Assert.Null(GanssSonix.Decode(frame[..^1]));
        Assert.Null(GanssSonix.Decode(GanssSonix.Query()));
        frame[26] = 101;
        Assert.Null(GanssSonix.Decode(frame));
        frame[26] = 0;
        Assert.Null(GanssSonix.Decode(frame));
    }

    [Theory]
    [InlineData("098F00020100F00000")]
    [InlineData("098F010E0100F00000")]
    [InlineData("098F01120100F00000")]
    public void GuardAndCandidateCodesDoNotAuthorizeBattery(string reply)
    {
        int sends = 0;
        Assert.Null(VigilWatt.Core.Plugins.Incott.IncottPlugin.Read(_ => ++sends == 1,
            () => Convert.FromHexString(reply), _ => { }));
        Assert.Equal(1, sends);
    }

    [Theory]
    [InlineData("10", "N3")]
    [InlineData("12", "M3")]
    [InlineData("18", "M3S")]
    [InlineData("19", null)]
    public void ShortTelinkRequiresBothIdsAndLink(string pid, string? name)
    {
        var bond = Convert.FromHexString($"5103008A24{pid}FF01".PadRight(42, '0'));
        var state = Convert.FromHexString($"510601008A24{pid}FF00000949".PadRight(42, '0'));
        Assert.Equal(name, DarmosharkReplay.ParseTelink(0xFF30, bond, state)?.Model);
        Assert.Null(DarmosharkReplay.ParseTelink(0xFF30, bond, state[..^1]));
        state[10] = 1;
        Assert.Null(DarmosharkReplay.ParseTelink(0xFF30, bond, state));
        state[10] = 9;
        bond[5] ^= 1;
        Assert.Null(DarmosharkReplay.ParseTelink(0xFF30, bond, state));
    }

    [Fact]
    public void SharedReceiverReadCannotIdentifyMouse()
    {
        var frame = Convert.FromHexString("08040000000250000FAD0000000000003B");
        Assert.Equal(80, GWolvesReplay.ParseReceiver(0x33E4, 0x3854, 0xFF02, 2, frame));
        Assert.Null(GWolvesReplay.ParseReceiver(0x33E4, 0x3817, 0xFF02, 2, frame));
        frame[6]++;
        Assert.Null(GWolvesReplay.ParseReceiver(0x33E4, 0x3854, 0xFF02, 2, frame));
        Assert.Equal(GWolvesReplay.Request(0x3917), GWolvesReplay.Request(0x3517));
        Assert.Equal(GWolvesReplay.Request(0x3908), GWolvesReplay.Request(0x3508));
    }

    [Fact]
    public async Task SonixSkipsBusyOrClosedInput()
    {
        var info = new HidDeviceInfo { DevicePath = "fake", InputReportLength = 33 };
        using var busy = new HidDeviceHandle(info, new MemoryStream(new byte[33 * 8]));
        using var closed = new HidDeviceHandle(info, new MemoryStream());
        Assert.False(await GanssSonix.WaitForQuietAsync(busy));
        Assert.False(await GanssSonix.WaitForQuietAsync(closed));
    }
}
