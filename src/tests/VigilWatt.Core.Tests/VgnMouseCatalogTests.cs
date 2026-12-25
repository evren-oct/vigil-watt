using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Pulsar;
using VigilWatt.Core.Plugins.Vgn;
using Xunit;

namespace VigilWatt.Core.Tests;

public class VgnMouseCatalogTests
{
    private static HidDeviceInfo Mouse(ushort pid, string mi = "mi_01", byte? output = 0xB3,
        ushort length = 64, ushort usage = 1)
        => new()
        {
            DevicePath = $@"\\?\hid#vid_391d&pid_{pid:x4}&{mi}#sample",
            VendorId = 0x391D, ProductId = pid, UsagePage = 0xFFC1, Usage = usage,
            InputReportLength = length, OutputReportLength = length, OutputReportId = output,
        };

    [Fact]
    public void Catalog_OnlyFiveRoutesAreActive_AndNoSharedCandidateFallsThrough()
    {
        using var stream = typeof(VgnPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Vgn.vgn-mice.json")!;
        using var json = JsonDocument.Parse(stream);
        var rows = json.RootElement.EnumerateArray().ToArray();
        Assert.Equal(61, rows.Length);
        var active = new List<string>();
        var pulsar = new PulsarPlugin();
        foreach (var row in rows)
        {
            var id = row.GetProperty("id").GetString()!;
            var family = row.GetProperty("family").GetString();
            var pid = Convert.ToUInt16(id[5..], 16);
            var info = family == "vgn-kc2" ? Mouse(pid) : new HidDeviceInfo
            {
                DevicePath = "test", VendorId = Convert.ToUInt16(id[..4], 16), ProductId = pid,
                UsagePage = 0xFF02, Usage = 2, InputReportLength = 17, OutputReportLength = 17,
            };
            var match = VgnMouseCatalog.Match(info);
            Assert.Equal(id, match?.Id);
            Assert.Equal(family, match?.Family);
            Assert.False(pulsar.IsCandidateForTest(info));
            if (VgnPlugin.CanQuery(info))
            {
                Assert.Equal(family, VgnPlugin.ProtocolFor(info));
                active.Add(id);
            }
            else if (VgnPlugin.ProtocolFor(info) is string protocol)
            {
                Assert.Equal("vgn/kc2", protocol);
                Assert.Equal("kc2", VgnRoutes.Resolve(info)?.Listen);
            }
            else Assert.Empty(new VgnPlugin().GetOwnershipCandidates(info));
        }
        Assert.Equal(new[] { "3554:FB56", "3554:FB57", "391D:1026", "391D:1A21", "391D:1A23" },
            active.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TurboPlus_RequiresExactInterfaceAndDoesNotAuthorizeWiredPeer()
    {
        Assert.Equal("vgn-kc2", VgnPlugin.ProtocolFor(Mouse(0x1A21, "MI_01&Col02")));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1024)));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, "mi_02")));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, "mi_010")));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, "mi_02#mi_01")));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, length: 65)));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, usage: 2)));
        Assert.Null(VgnPlugin.ProtocolFor(Mouse(0x1A21, output: 0xB5)));
    }

    [Theory]
    [InlineData(0xB4, 6, 64, 36, 36)]
    [InlineData(0xB4, 6, 64, 0xA4, 36)]
    [InlineData(0xB4, 6, 64, 100, 100)]
    [InlineData(0xB3, 6, 64, 36, 0)]
    [InlineData(0xB4, 3, 64, 36, 0)]
    [InlineData(0xB4, 6, 63, 36, 0)]
    [InlineData(0xB4, 6, 64, 0, 0)]
    [InlineData(0xB4, 6, 64, 101, 0)]
    public void TurboPlus_RejectsEchoTruncationAndInvalidLevel(byte report, byte cmd, int length, byte raw, int expected)
    {
        var frame = new byte[length];
        frame[0] = report;
        frame[1] = cmd;
        frame[20] = raw;
        var reply = VgnMouseCatalog.Active(Mouse(0x1A21))!.ReplyId!.Value;
        Assert.Equal(expected > 0, VgnCodec.TryParseTurboPlus(frame, reply, out int level));
        Assert.Equal(expected, level);
    }

    [Fact]
    public void Query_UsesOneReadOnlyRequest_RejectsStaleProtocolAndRevocation()
    {
        byte[] bytes = new byte[192];
        bytes[64] = 0xB4;
        bytes[65] = 6;
        bytes[84] = 0xA4;
        using var stream = new MemoryStream(bytes);
        using var handle = new HidDeviceHandle(Mouse(0x1A21), stream);
        handle.Authorize(op => op == ActiveOperation.BatteryRead);
        Assert.Null(VgnPlugin.QueryProtocol(handle, "vgn-y2"));
        Assert.Equal(0, stream.Position);
        var reading = VgnPlugin.QueryProtocol(handle, "vgn-kc2");
        Assert.Equal(36, reading?.Percent);
        Assert.Equal(ChargingState.Unknown, reading?.Charging);
        Assert.Equal(VgnCodec.BuildConfigRequest(), bytes[..64]);
        Assert.Equal(128, stream.Position);
        handle.RevokeAuthorization();
        Assert.Null(VgnPlugin.QueryProtocol(handle, "vgn-kc2"));
        Assert.Equal(128, stream.Position);
    }

    [Theory]
    [InlineData(0xF503, "vgn-f1-pm")]
    [InlineData(0xFB3E, "vgn-y2")]
    public void CandidateOnly_RefusesEvenWithHandlePermission(ushort pid, string family)
    {
        var info = new HidDeviceInfo
        {
            DevicePath = "candidate", VendorId = 0x3554, ProductId = pid,
            UsagePage = 0xFF02, Usage = 2, InputReportLength = 17, OutputReportLength = 17,
        };
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);
        Assert.Null(VgnPlugin.QueryProtocol(handle, family));
        Assert.Equal(0, stream.Length);
    }
}
