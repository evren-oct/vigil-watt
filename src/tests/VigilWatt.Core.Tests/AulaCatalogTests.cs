using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Aula;
using VigilWatt.Core.Plugins.Eweadn;
using VigilWatt.Core.Plugins.Ganss;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能：验证 AULA 型号、会话、传输边界及共享接收器分流。
/// 2026/12/25 08:39:00 Codex
/// </summary>
public class AulaCatalogTests
{
    private static HidDeviceInfo Info(ushort vid, ushort pid, string path, string product, ushort page,
        ushort usage, ushort size, byte report = 0, ushort feature = 0, ushort rev = 0, string maker = "")
        => new()
        {
            DevicePath = $@"\\?\HID#VID_{vid:X4}&PID_{pid:X4}&{path}#test",
            VendorId = vid, ProductId = pid, Product = product, Manufacturer = maker, Version = rev,
            UsagePage = page, Usage = usage, InputReportLength = size, OutputReportLength = size,
            OutputReportId = report, FeatureReportLength = feature
        };

    private static byte[] Frame(string hex, int size = 33)
    {
        byte[] data = new byte[size];
        Convert.FromHexString(hex).CopyTo(data, 0);
        return data;
    }

    private static HidDeviceInfo Se(string path = "MI_01&Col04", ushort rev = 0x0212,
        ushort size = 33, string maker = "XC TECH", ushort pid = 0x5B5F)
        => Info(0x248D, pid, path, "Wireless-Receiver", 0xFF00, 1, 0, 0, size, rev, maker);

    private static byte[] Wireless()
        => Convert.FromHexString("0C012000010110004D3035377001002556024C00FF010000A52930FFFF01078025");

    [Fact]
    public void Sc580SeContributorFrameRequiresSequenceAndDescriptor()
    {
        var info = Se();
        var r = AulaCatalog.Match(info)!;
        Assert.Equal(Frame("0C01200001"), r.Build(1));
        Assert.Throws<InvalidOperationException>(() => r.Build());
        Assert.Equal((76, ChargingState.Discharging), AulaCatalog.Decode(r, Wireless(), 1)!.Value);
        Assert.Null(AulaCatalog.Decode(r, Wireless(), 2));
        Assert.Null(AulaCatalog.Decode(r, Wireless()[..32], 1));
        Assert.Null(AulaCatalog.Decode(r, r.Build(1), 1));
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        Assert.Null(AulaBatteryReader.Read(handle, r));
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 1)]
    [InlineData(6, 0)]
    [InlineData(8, 65)]
    [InlineData(11, 56)]
    [InlineData(18, 101)]
    [InlineData(19, 2)]
    [InlineData(19, 3)]
    [InlineData(21, 0)]
    [InlineData(21, 2)]
    public void RejectWrongModelStatusAndLink(int at, byte value)
    {
        var frame = Wireless();
        frame[at] = value;
        Assert.Null(AulaCatalog.Decode(AulaCatalog.Match(Se())!, frame, 1));
    }

    [Fact]
    public void ChargingPlaceholderIsNotFull()
    {
        var f = Wireless();
        var r = AulaCatalog.Match(Se())!;
        f[18] = 100;
        f[19] = 1;
        var reading = AulaCatalog.Decode(r, f, 1)!.Value;
        Assert.Null(reading.Percent);
        Assert.Equal(ChargingState.Charging, reading.Charging);
        f[19] = 2;
        Assert.Equal((100, ChargingState.Full), AulaCatalog.Decode(r, f, 1)!.Value);
    }

    [Fact]
    public void SiblingsAndInstanceTokensDoNotAuthorize()
    {
        foreach (var info in new[] { Se("mi_01&col03"), Se("mi_01&col040"), Se("mi_01#mi_01&col04"),
            Se(rev: 0x0211), Se(size: 32), Se(maker: "DA TECH"), Se(pid: 0x5B5E) })
        {
            Assert.Null(AulaCatalog.Match(info));
            Assert.Empty(new AulaPlugin().GetOwnershipCandidates(info));
        }
    }

    [Fact]
    public void StandardSc580RequiresChecksumAndModel()
    {
        var r = AulaCatalog.Match(Info(0x089D, 0x062F, "MI_02", "Wireless-Receiver", 0xFF02, 0, 33))!;
        Assert.Equal(Frame("00300001"), r.Build());
        var f = Frame("003000010B4D313337011611AA004801");
        f[^1] = unchecked((byte)f.Skip(5).Sum(x => x));
        Assert.Equal((72, ChargingState.Discharging), AulaCatalog.Decode(r, f)!.Value);
        f[^1] ^= 1;
        Assert.Null(AulaCatalog.Decode(r, f));
        f[8]--;
        f[^1] = unchecked((byte)f.Skip(5).Take(27).Sum(x => x));
        Assert.Null(AulaCatalog.Decode(r, f));
        Assert.Null(AulaCatalog.Decode(r, Frame("00D1015D00011101")));
    }

    [Theory]
    [InlineData("0C012002170110004D3336303201111136046401FF0000DA6310FFFF0001080020")]
    [InlineData("0C0120001C0110004D3336303201111136041100FF0100DA6310FFFF0001080020")]
    public void Sc360EvidenceUsesLiteralBytes(string hex)
    {
        var data = Convert.FromHexString(hex);
        Assert.Equal("AULA SC360", AulaCatalog.SharedName(data));
        data[12] = 0;
        Assert.Null(AulaCatalog.SharedName(data));
        Assert.Null(AulaCatalog.SharedName(data[..19]));
        Assert.Equal("英菲克 IN9", AulaCatalog.SharedName(Convert.FromHexString(
            "0C012000010110004D3930393401002514FF5100FF010000B7B76238FFC767096D")));
    }

    [Theory]
    [InlineData("A6381227")]
    [InlineData("A6383827")]
    [InlineData("A6384727")]
    public void V2cChecksDeviceAndPage(string identity)
    {
        var r = AulaCatalog.Match(Info(0x0C45, 0xFEFC, "MI_02", "AULA F87ProV2C Dongle  ", 0xFF80, 1, 33))!;
        var f = Frame("0055101800");
        Convert.FromHexString(identity).CopyTo(f, 13);
        f[26] = 35;
        Assert.Equal((35, ChargingState.Unknown), AulaCatalog.Decode(r, f)!.Value);
        f[4] = 24;
        Assert.Null(AulaCatalog.Decode(r, f));
        f[4] = 0;
        f[13] = 0;
        Assert.Null(AulaCatalog.Decode(r, f));
    }

    [Fact]
    public void SharedInterfacesHaveOneOwner()
    {
        var d = Info(0x0C45, 0xFEFE, "MI_03", "AULA F87ProV2D Dongle", 0xFF60, 97, 33);
        var max = Info(0x05AC, 0x024F, "MI_03", "F99 MAX Dongle", 0xFF60, 97, 33);
        Assert.Empty(new EweadnPlugin().GetOwnershipCandidates(d));
        Assert.Empty(new GanssPlugin().GetOwnershipCandidates(max));
        var v2d = AulaCatalog.Match(d)!;
        var reply = Frame("0055101800");
        reply[26] = 74;
        Assert.Equal((74, ChargingState.Unknown), AulaCatalog.Decode(v2d, reply)!.Value);
        reply[4] = 24;
        Assert.Null(AulaCatalog.Decode(v2d, reply));
        Assert.Single(new AulaPlugin().GetOwnershipCandidates(d));
        Assert.Single(new AulaPlugin().GetOwnershipCandidates(max));
        Assert.Single(new EweadnPlugin().GetOwnershipCandidates(
            Info(0x0C45, 0xFEFE, "MI_03", "X87", 0xFF60, 97, 33)));
        Assert.Single(new GanssPlugin().GetOwnershipCandidates(
            Info(0x05AC, 0x024F, "MI_03", "F108Pro Dongle", 0xFF60, 97, 33)));
        Assert.Null(AulaCatalog.Match(Info(0x0C45, 0xFEFE, "MI_03", "2.4G Dongle", 0xFF60, 97, 33)));
    }

    [Fact]
    public void F99MaxRequiresBothPagesAndStopsOnRevocation()
    {
        var r = AulaCatalog.Match(Info(0x05AC, 0x024F, "MI_03", "F99 MAX Dongle", 0xFF60, 97, 33))!;
        var first = Frame("0055101800");
        Convert.FromHexString("450C0A80").CopyTo(first, 13);
        first[26] = 63;
        var last = Frame("0055101818000001");
        var queue = new Queue<byte[]>([first, last]);
        var writes = new List<byte[]>();
        var result = AulaBatteryReader.Exchange(r, f => { writes.Add(f); return true; }, queue.Dequeue);
        Assert.Equal((63, ChargingState.Unknown), result!.Value);
        Assert.Equal(2, writes.Count);
        Assert.Equal(Frame("00AA101800"), writes[0]);
        Assert.Equal(Frame("00AA101818000001"), writes[1]);
        int count = 0;
        Assert.Null(AulaBatteryReader.Exchange(r, _ => ++count == 1, () => first));
        Assert.Equal(2, count);
        Assert.Null(AulaBatteryReader.Exchange(r, _ => true, () => first));
        count = 0;
        var overlap = new Queue<byte[]>([first, first, last]);
        Assert.Null(AulaBatteryReader.Exchange(r, _ => true, overlap.Dequeue));
        var stale = new Queue<byte[]>([last, first, last[..^1]]);
        Assert.Null(AulaBatteryReader.Exchange(r, _ => true, () => stale.TryDequeue(out var page) ? page : null));
        first[13] = 0;
        Assert.Null(AulaBatteryReader.Exchange(r, _ => ++count > 0, () => first));
        Assert.Equal(1, count);
    }

    [Fact]
    public void V9HasNoSessionOrConfigurationWrites()
    {
        var r = AulaCatalog.Match(Info(0x320F, 0x22BA, "mi_01&col02", "AULA-V9Pro+", 0xFF1C, 146, 64, 4))!;
        var answer = Frame("0400001A000000005001", 64);
        int writes = 0;
        var reading = AulaBatteryReader.Exchange(r, frame =>
        {
            writes++;
            Assert.Equal(Frame("0400001A", 64), frame);
            return true;
        }, () => answer);
        Assert.Equal(1, writes);
        Assert.Equal((80, ChargingState.Charging), reading!.Value);
        Assert.Null(AulaCatalog.Decode(r, r.Build()));
        Assert.Null(AulaCatalog.Match(Info(0x320F, 0x22BA, "mi_01", "AULA-V9", 0xFF1C, 146, 64, 4)));
    }

    [Theory]
    [InlineData(0x249A, 0x5C2F, "MI_02", "", 0xFF01, 16, 33, "00C0013301")]
    [InlineData(0x320F, 0x22A0, "MI_01", "AULA-8K Dongle", 0xFF1C, 146, 64, "0400001A000000003301")]
    [InlineData(0x0C45, 0xFEFC, "MI_03", "AULA NOVA98 Dongle", 0xFF80, 1, 33, "0055101800")]
    [InlineData(0x0C45, 0xFEFC, "MI_02", "MINI60HE MAX Dongle", 0xFF80, 1, 33, "0055101800")]
    [InlineData(0x0C45, 0xFEFE, "MI_03", "MINI 60 HE PRO Dongle", 0xFF60, 97, 33, "0055101800")]
    public void ListeningNeverSends(ushort vid, ushort pid, string path, string product, ushort page,
        ushort usage, ushort size, string prefix)
    {
        var r = AulaCatalog.Match(Info(vid, pid, path, product, page, usage, size))!;
        var frame = Frame(prefix, size);
        if (vid == 0x0C45) frame[26] = 51;
        Assert.Throws<InvalidOperationException>(() => r.Build());
        var result = AulaBatteryReader.Exchange(r, _ => throw new InvalidOperationException(), () => frame);
        Assert.Equal((51, ChargingState.Unknown), result!.Value);
    }

    [Theory]
    [InlineData("AB474D8603010151", 81, false)]
    [InlineData("AB474D860401470201", 71, false)]
    [InlineData("AB474D860401470102", 71, false)]
    [InlineData("AB474D8603010051", null, true)]
    [InlineData("AB474D860400470102", null, true)]
    [InlineData("AB474D860401000102", null, false)]
    public void HeadsetVariants(string hex, int? expected, bool disconnected)
    {
        Assert.True(AulaG9Codec.TryParse(Frame(hex, 64), out var pct, out var status, out var offline));
        Assert.Equal(expected, pct);
        Assert.Equal(disconnected, offline);
        Assert.Equal(ChargingState.Unknown, status);
    }

    [Theory]
    [InlineData("AB474D8603020147")]
    [InlineData("AB474D860401650101")]
    [InlineData("AB474D860402220101")]
    [InlineData("AB474D060100")]
    [InlineData("AB474D860501010101")]
    public void HeadsetRejectsInvalidOrAudioCommands(string hex)
        => Assert.False(AulaG9Codec.TryParse(Frame(hex, 64), out _, out _));

    [Fact]
    public void G9SecondIdentityRequiresProduct()
    {
        var g9 = new AulaG9Plugin();
        Assert.Single(g9.GetOwnershipCandidates(Info(0x38A6, 0x0021, "mi_03", "AULA G9", 0xFFAB, 0, 64)));
        Assert.Empty(g9.GetOwnershipCandidates(Info(0x38A6, 0x0021, "mi_03", "Other", 0xFFAB, 0, 64)));
        Assert.Empty(g9.GetOwnershipCandidates(Info(0x38A6, 0x0030, "mi_03", "AULA G9", 0xFFAB, 0, 33)));
    }
}
