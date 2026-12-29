using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Vgn;
using VigilWatt.Core.Plugins.Pulsar;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Plugins.Rapoo;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能：核对 VGN 身份权限、查询字节及输入解析。
/// 2026/12/24 23:04:00 Codex
/// </summary>
public sealed class VgnRouteTests
{
    private static HidDeviceInfo Interface(ushort vid, ushort pid, string path, ushort page, ushort usage,
        ushort input, ushort output, byte? report = null, ushort feature = 0, string product = "", ushort version = 0)
        => new()
        {
            DevicePath = $@"\\?\hid#vid_{vid:x4}&pid_{pid:x4}&{path}#sample",
            VendorId = vid, ProductId = pid, UsagePage = page, Usage = usage, InputReportLength = input,
            OutputReportLength = output, OutputReportId = report, FeatureReportLength = feature,
            Product = product, Version = version,
        };

    [Fact]
    public void F1ProRequiresExactBatteryCollectionAndKeepsOtherReceiversPassive()
    {
        HidDeviceInfo Mouse(string path = "mi_01&col05", ushort pid = 0xF503, byte? id = 8,
            ushort page = 0xFF02, ushort usage = 2, ushort input = 17, ushort output = 17)
            => Interface(0x3554, pid, path, page, usage, input, output, id);
        var info = Mouse();
        var route = VgnRoutes.Resolve(info)!;
        Assert.True(VgnPlugin.CanQuery(info));
        Assert.Equal("VGN F1 Pro", VgnRoutes.Display(info));
        Assert.Equal("0804000000000000000000000000000049", Convert.ToHexString(VgnRoutes.Request(route)));
        var reply = Convert.FromHexString("0804000000025F001005000000000000D3");
        Assert.Equal(95, VgnReadback.DecodeInput(route, reply, 17)?.Percent);
        Assert.True(VgnY2Codec.TryParseBattery(reply, out _, out var state, out int mv));
        Assert.Equal(ChargingState.Discharging, state);
        Assert.Equal(4101, mv);
        reply[^1] ^= 1;
        Assert.Null(VgnReadback.DecodeInput(route, reply, 17));
        Assert.Equal("compx", VgnRoutes.Resolve(Mouse(pid: 0xF502))?.Listen);
        foreach (var bad in new[] { Mouse("mi_01&col050"), Mouse("mi_02#mi_01&col05"),
            Mouse(pid: 0xF502), Mouse(id: null), Mouse(id: 1), Mouse(usage: 1), Mouse(page: 0xFF04),
            Mouse(input: 20), Mouse(output: 20) })
            Assert.False(VgnPlugin.CanQuery(bad));
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);
        Assert.Null(VgnReadback.Read(handle, route));
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData(0x391D, 0x1A25, "ryMouse", "00F700000000000008", 65, 0)]
    [InlineData(0x391D, 0x1A04, "ryMouse", "00F700000000000008", 65, 0)]
    [InlineData(0x391D, 0x1028, "ryCable", "008A00000000000075", 65, 0)]
    [InlineData(0x391D, 0x2A05, "ryKeyboard", "00F700000000000008", 65, 0)]
    [InlineData(0x391D, 0x1A2A, "falcon", "A00225", 64, 0)]
    [InlineData(0x258A, 0x024F, "v3", "134A01", 20, 0x5E)]
    [InlineData(0x391D, 0x2A03, "v4", "0987000001", 64, 0x6E)]
    public void QueriesAreExactAndRequireDescriptor(ushort vid, ushort pid, string mode, string hex, int size, byte end)
    {
        var route = VgnRoutes.Find(vid, pid)!;
        var expected = new byte[size];
        Convert.FromHexString(hex).CopyTo(expected, 0);
        expected[^1] = end;
        Assert.Equal(mode, route.Query);
        Assert.Equal(expected, VgnRoutes.Request(route));
        Assert.Null(VgnReadback.Decode(mode, expected));
        ushort io = (ushort)(size == 65 ? 0 : size);
        var info = Interface(vid, pid, route.Path.ToUpperInvariant(), route.Page!.Value, route.Usage!.Value,
            io, io, expected[0], (ushort)(size == 65 ? 65 : 0), "Falcon 3 Extreme", 0x0129);
        Assert.True(VgnPlugin.CanQuery(info));
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        Assert.Null(VgnPlugin.QueryProtocol(handle, route.Protocol));
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData("ryMouse", 65, "0000005C", 92)]
    [InlineData("ryCable", 65, "008A52", 82)]
    [InlineData("ryKeyboard", 65, "0000523F00000003", 82)]
    [InlineData("falcon", 64, "A1022557", 87)]
    [InlineData("ld", 33, "A0022564", 100)]
    [InlineData("v4", 64, "0987000001000239", 57)]
    [InlineData("yjx", 65, "00553000000000000022", 34)]
    [InlineData("king", 64, "20110000000000000800000000000000004A", 74)]
    [InlineData("n87", 64, "F0300235020000003300", 51)]
    [InlineData("ws", 17, "0400001A060000005801", 88)]
    [InlineData("siren", 13, "020B0100FF", 10)]
    [InlineData("siren", 13, "020B010009", 100)]
    [InlineData("zhou", 64, "55652A", 42)]
    public void FrameLayout(string mode, int length, string prefix, int expected)
    {
        byte[] frame = new byte[length];
        Convert.FromHexString(prefix).CopyTo(frame, 0);
        Assert.Equal((expected, ChargingState.Unknown), VgnReadback.Decode(mode, frame)!.Value);
        Assert.Null(VgnReadback.Decode(mode, frame[..2]));
        frame[0] ^= 1;
        Assert.Null(VgnReadback.Decode(mode, frame));
    }

    [Fact]
    public void V3ContributorFrameChecksChargeAndChecksum()
    {
        var frame = Convert.FromHexString("134A0100026310000000000000000000000000D3");
        Assert.Equal((99, ChargingState.Charging), VgnReadback.Decode("v3", frame)!.Value);
        frame[^1]++;
        Assert.Null(VgnReadback.Decode("v3", frame));
    }

    [Theory]
    [InlineData("ryMouse", 65, "000000640001")]
    [InlineData("ryMouse", 65, "00000065")]
    [InlineData("ryKeyboard", 65, "0000523F01000003")]
    [InlineData("ryKeyboard", 65, "0000523F00000002")]
    [InlineData("ryKeyboard", 65, "0000523F000000030001")]
    [InlineData("v4", 64, "0987000001000039")]
    [InlineData("falcon", 33, "A1022557")]
    [InlineData("yjx", 65, "0055300000000000002201")]
    [InlineData("n87", 64, "F0300234020000003300")]
    [InlineData("ws", 17, "0400001A06")]
    [InlineData("siren", 13, "020B01000A")]
    [InlineData("zhou", 64, "556501")]
    public void InvalidFramesAreSilent(string mode, int length, string prefix)
    {
        byte[] frame = new byte[length];
        Convert.FromHexString(prefix).CopyTo(frame, 0);
        Assert.Null(VgnReadback.Decode(mode, frame));
    }

    [Fact]
    public void SharedCatalogIdsDoNotGrantAnotherBrandAccess()
    {
        var ace = Interface(0x3837, 0x3026, "mi_01", 1, 0, 8, 0);
        var dragonfly = Interface(0x3837, 0x4042, "mi_02", 0xFF01, 16, 65, 0);
        var shared = Interface(0x3554, 0xFA09, "mi_01&col01", 0xFF02, 2, 20, 20, 0x13);
        var rapoo = new RapooPlugin();
        Assert.True(rapoo.IsCandidateForTest(ace));
        Assert.False(rapoo.IsCandidateForTest(dragonfly));
        Assert.False(MchoseIdentityResolver.Default.Resolve(ace).Claimable);
        Assert.False(MchoseIdentityResolver.Default.Resolve(dragonfly).Claimable);
        Assert.Equal("yjx", VgnRoutes.Resolve(dragonfly)?.Listen);
        Assert.Null(VgnPlugin.ProtocolFor(shared));
        foreach (var info in new[] { ace, dragonfly, shared })
            Assert.False(VgnPlugin.CanQuery(info));
    }

    [Fact]
    public void Issue109AndNearbyInterfacesHaveNoAuthorization()
    {
        foreach (var info in new[] {
            Interface(0x391D, 0x1A25, "mi_01&col04", 0xFFFF, 1, 4, 0),
            Interface(0x391D, 0x1A25, "mi_01&col01", 0xFFFF, 2, 0, 0, feature: 64),
            Interface(0x391D, 0x1A25, "mi_01&col02#mi_01&col01", 0xFFFF, 2, 0, 0, feature: 65),
            Interface(0x391D, 0x1A25, "mi_01&col010", 0xFFFF, 2, 0, 0, feature: 65),
            Interface(0x391D, 0x1A2A, "mi_00&col03", 0xFFA0, 2, 64, 64, 0xA0),
            Interface(0x391D, 0x2A03, "mi_03", 0xFF60, 97, 64, 64, 0x08),
            Interface(0x3554, 0xFA09, "mi_01&col01", 0xFF02, 2, 20, 20, 0x13),
        }) Assert.Null(VgnPlugin.ProtocolFor(info));
    }

    [Fact]
    public void SharedKeyboardDoesNotInheritV98()
    {
        HidDeviceInfo Keyboard(string name) => Interface(0x320F, 0x5088, "mi_01&col01",
            0xFF1C, 0x92, 64, 64, 4, product: name);
        Assert.True(VgnPlugin.CanQuery(Keyboard("VGN V98 Pro")));
        foreach (string name in new[] { "", "Rainy75", "VGN S99", "VGN V98pro V2" })
            Assert.False(VgnPlugin.CanQuery(Keyboard(name)));
    }

    [Fact]
    public void PassiveProbeNeverWrites()
    {
        var info = Interface(0x391D, 0x1A20, "mi_01", 0xFFC1, 1, 64, 64);
        var frame = new byte[64];
        frame[0] = 0xB4;
        frame[1] = 6;
        frame[20] = 77;
        using var stream = new MemoryStream(frame, writable: false);
        using var handle = new HidDeviceHandle(info, stream);
        Assert.False(VgnPlugin.CanQuery(info));
        Assert.Throws<InvalidOperationException>(() => VgnRoutes.Request(VgnRoutes.Resolve(info)!));
        Assert.Equal(77, VgnPlugin.QueryProtocol(handle, "vgn/kc2")?.Percent);
        var reply = VgnY2Codec.BuildCommand(4);
        reply[6] = 88;
        reply[16] = VgnY2Codec.Checksum(reply.AsSpan(1));
        Assert.Equal(88, VgnReadback.Decode("compx", reply)?.Percent);
        reply[16]++;
        Assert.Null(VgnReadback.Decode("compx", reply));
    }

    [Fact]
    public void EntireCatalogSeparatesAuthorizationFromInputOnly()
    {
        using var stream = typeof(VgnPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Vgn.vgn-catalog.json")!;
        using var json = System.Text.Json.JsonDocument.Parse(stream);
        int active = 0, passive = 0, reference = 0, legacy = 0;
        foreach (var item in json.RootElement.GetProperty("devices").EnumerateArray())
        {
            var id = item.GetProperty("id").GetString()!;
            ushort vid = Convert.ToUInt16(id[..4], 16), pid = Convert.ToUInt16(id[5..], 16);
            var route = VgnRoutes.Find(vid, pid)!;
            if (route.Legacy != null) { legacy++; continue; }
            if (route.Enabled) { active++; continue; }
            Assert.Throws<InvalidOperationException>(() => VgnRoutes.Request(route));
            if (route.Listen == null)
            {
                reference++;
                Assert.False(VgnPlugin.CanQuery(Interface(vid, pid, route.Path,
                    route.Page ?? 0, route.Usage ?? 0, 64, 64, feature: 65)));
                continue;
            }
            passive++;
            var rule = json.RootElement.GetProperty("rules").GetProperty(route.Listen);
            var size = rule.GetProperty("minSize").GetUInt16();
            var info = Interface(vid, pid, route.Path, route.Page!.Value, route.Usage!.Value,
                size, rule.TryGetProperty("outputSize", out var o) ? o.GetUInt16() : size, product: route.Product ?? "");
            Assert.Equal(route.Protocol, VgnPlugin.ProtocolFor(info));
            Assert.False(VgnPlugin.CanQuery(info));
            Assert.Null(VgnReadback.DecodeInput(route, new byte[size], size));
        }
        Assert.Equal((10, 89, 66, 6), (active, passive, reference, legacy));
    }

    [Fact]
    public void SameFamilyDoesNotShareChargingEvidence()
    {
        var frame = Convert.FromHexString("134A0100026310000000000000000000000000D3");
        var passive = VgnRoutes.Find(0x258A, 0x027F)!;
        Assert.Equal((99, ChargingState.Unknown), VgnReadback.DecodeInput(passive, frame, 20)!.Value);
        Assert.Null(VgnReadback.DecodeInput(passive, frame, 64));
    }

    [Theory]
    [InlineData(0xF505, "VGN Dragonfly 4K Receiver")]
    [InlineData(0xF506, "VGN F1 MOBA")]
    public void MobaRequiresRecordedProductAndBatteryInterface(ushort pid, string product)
    {
        HidDeviceInfo Port(string name, byte? id = 8, string path = "mi_01&col05")
            => Interface(0x3554, pid, path, 0xFF02, 2, 17, 17, id, product: name);
        var info = Port(product);
        var route = VgnRoutes.Resolve(info)!;
        Assert.True(VgnPlugin.CanQuery(info));
        Assert.False(new PulsarPlugin().IsCandidateForTest(info));
        Assert.False(VgnPlugin.CanQuery(Port("VGN F1 Pro")));
        Assert.False(VgnPlugin.CanQuery(Port(product, null)));
        var passive = VgnRoutes.Resolve(Port(""))!;
        Assert.Equal("compx", passive.Listen);
        Assert.False(passive.Enabled);
        Assert.Throws<InvalidOperationException>(() => VgnRoutes.Request(passive));
        Assert.False(VgnPlugin.CanQuery(Port(product, 8, "mi_01&col04")));
        Assert.Equal("0804000000000000000000000000000049", Convert.ToHexString(VgnRoutes.Request(route)));
        var reply = Convert.FromHexString("0804000000023C010F5E0000000000009D");
        Assert.Equal((60, ChargingState.Charging), VgnReadback.DecodeInput(route, reply, 17)!.Value);
        Assert.Null(VgnReadback.DecodeInput(route, reply[..16], 17));
        reply[6] = 101;
        reply[^1] = VgnY2Codec.Checksum(reply.AsSpan(1));
        Assert.Null(VgnReadback.DecodeInput(route, reply, 17));
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => false);
        Assert.Null(VgnReadback.Read(handle, route));
        Assert.Equal(0, stream.Length);
    }
}
