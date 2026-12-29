using System.Reflection;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Atk;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 ATK 接收器接口筛选和 VXE R1 Nearlink 名称映射，不发送硬件报文。
/// 2026/10/27 10:38:00 lu250
/// </summary>
public class AtkReceiverTests
{
    private static HidDeviceInfo Info(ushort pid, ushort page, ushort input, ushort output, string serial = "")
        => new()
        {
            DevicePath = $@"\\?\hid#vid_373b&pid_{pid:x4}&mi_01&col05#test",
            VendorId = 0x373B, ProductId = pid, UsagePage = page, Usage = 2, OutputReportId = 8,
            InputReportLength = input, OutputReportLength = output,
            Product = "NK mouse NANO dongle", SerialNumber = serial,
        };

    [Fact]
    public void CompxReceiverNeedsExactProductCollectionAndReport()
    {
        HidDeviceInfo Receiver(ushort pid = 0xF58E, string product = "VXE Mouse 1K Dongle",
            string path = "mi_01&col05", byte? report = 8, ushort usage = 2, ushort size = 17)
            => new()
            {
                DevicePath = $@"\\?\hid#vid_3554&pid_{pid:x4}&{path}#test", Product = product,
                VendorId = 0x3554, ProductId = pid, UsagePage = 0xFF02, Usage = usage,
                OutputReportId = report, InputReportLength = size, OutputReportLength = size,
            };
        var atk = new AtkPlugin();
        var pulsar = new VigilWatt.Core.Plugins.Pulsar.PulsarPlugin();
        Assert.Single(atk.GetOwnershipCandidates(Receiver()));
        Assert.Equal("VXE R1SE+", AtkRoutes.Resolve(Receiver())?.Model);
        Assert.Empty(pulsar.GetOwnershipCandidates(Receiver()));
        Assert.Single(pulsar.GetOwnershipCandidates(Receiver(0xF508)));
        Assert.Empty(atk.GetOwnershipCandidates(Receiver(0xF508)));
        Assert.Empty(atk.GetOwnershipCandidates(Receiver(0xFB56)));
        foreach (var bad in new[] { Receiver(product: ""), Receiver(product: "VXE Mouse"),
            Receiver(path: "mi_01&col050"), Receiver(path: "mi_01#mi_01&col05"),
            Receiver(report: null), Receiver(report: 1), Receiver(usage: 1), Receiver(size: 20) })
        {
            Assert.Empty(atk.GetOwnershipCandidates(bad));
            Assert.Empty(pulsar.GetOwnershipCandidates(bad));
        }
        var reply = Convert.FromHexString("08040000000214000DF100000000000035");
        Assert.Equal(20, AtkCodec.TryParseReply(reply)?.Percent);
        Assert.Equal(3569, AtkCodec.ReadMillivolts(reply));
        reply[^1] ^= 1;
        Assert.Null(AtkCodec.TryParseReply(reply));
    }

    private static T Invoke<T>(AtkPlugin plugin, string method, object argument)
        => (T)typeof(AtkPlugin)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method
                && candidate.GetParameters() is [var parameter]
                && parameter.ParameterType.IsInstanceOfType(argument))
            .Invoke(plugin, [argument])!;

    [Theory]
    [InlineData(0x10C9, 0xFF02, 17, 17, true)]
    [InlineData(0x10C9, 0xFF02, 20, 20, false)]
    [InlineData(0x10C9, 0xFF02, 17, 20, false)]
    [InlineData(0x10C9, 0xFF02, 20, 17, false)]
    [InlineData(0x10C9, 0xFF04, 0, 0, false)]
    [InlineData(0x10C9, 0x0001, 8, 0, false)]
    [InlineData(0x10C7, 0xFF02, 17, 17, true)]
    [InlineData(0x10C7, 0xFF02, 20, 20, false)]
    [InlineData(0x101A, 0xFF02, 17, 17, true)]
    [InlineData(0x101B, 0xFF02, 17, 17, true)]
    [InlineData(0x1303, 0xFF02, 17, 17, true)]
    public void ReceiverClaimsOnlyBatteryInterface(int pid, int page, int input, int output, bool expected)
    {
        var plugin = new AtkPlugin();
        Assert.Equal(expected, Invoke<bool>(plugin, "IsCandidate",
            Info((ushort)pid, (ushort)page, (ushort)input, (ushort)output)));
    }

    [Fact]
    public void R1NkShowsModelInsteadOfGenericDongleName()
    {
        var plugin = new AtkPlugin();
        Assert.Equal("VXE R1 Nearlink", Invoke<string>(plugin, "BuildDisplayName", Info(0x10C9, 0xFF02, 17, 17)));
        Assert.Equal("VXE R1 Nearlink", Invoke<string>(plugin, "BuildDisplayName", Info(0x10C7, 0xFF02, 17, 17)));
    }

    [Fact]
    public void R1NkWiredBodyTakesOverOnlyItsReceiver()
    {
        var plugin = new AtkPlugin();
        var wireless = Info(0x10C9, 0xFF02, 17, 17);
        var wired = Info(0x10C7, 0xFF02, 17, 17);
        Assert.Empty(Invoke<IReadOnlyCollection<string>>(plugin, "SkipPathsForThisPass",
            new[] { Info(0x10C9, 0xFF02, 17, 17, "A"), Info(0x10C7, 0xFF02, 17, 17, "B") }));
        var other = Info(0x101B, 0xFF02, 17, 17);
        Assert.Equal(new[] { wireless.DevicePath }, Invoke<IReadOnlyCollection<string>>(plugin,
            "SkipPathsForThisPass", new[] { wireless, wired, other }));
        Assert.Empty(Invoke<IReadOnlyCollection<string>>(plugin,
            "SkipPathsForThisPass", new[] { wireless, other }));
        Assert.Empty(Invoke<IReadOnlyCollection<string>>(plugin,
            "SkipPathsForThisPass", new[] { wireless, Info(0x10C7, 0xFF02, 20, 20) }));
    }

    [Fact]
    public void R1NkKeepsSameIdentityAcrossWiredAndWireless()
    {
        var plugin = new AtkPlugin();
        var wireless = Invoke<string>(plugin, "IdFor", Info(0x10C9, 0xFF02, 17, 17).DevicePath);
        var wired = Invoke<string>(plugin, "IdFor", Info(0x10C7, 0xFF02, 17, 17).DevicePath);
        Assert.Equal(wireless, wired);
        Assert.NotEqual(wireless, Invoke<string>(plugin, "IdFor", Info(0x101B, 0xFF02, 17, 17).DevicePath));
    }

    [Fact]
    public void SharedReceiverDoesNotIdentifyAttachedMouse()
    {
        var plugin = new AtkPlugin();
        var receiver = Info(0x11D9, 0xFF02, 17, 17);
        var cable = Info(0x11E4, 0xFF02, 17, 17);
        Assert.NotEqual(AtkRoutes.Resolve(cable)!.Group, AtkRoutes.Resolve(receiver)!.Group);
        Assert.Equal(receiver.Product, Invoke<string>(plugin, "BuildDisplayName", receiver));
        Assert.Null(AtkRoutes.Resolve(Info(0x11B6, 0xFF04, 17, 17)));
    }
}
