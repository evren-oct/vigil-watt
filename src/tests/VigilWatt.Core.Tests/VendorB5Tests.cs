using VigilWatt.Core.Plugins.GWolves;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Machenike;
using VigilWatt.Core.Plugins.Thunderobot;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Plugins.Lingbao;
using VigilWatt.Core.Plugins.Langtu;
using VigilWatt.Core.Plugins.Valkyrie;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： L7 实录回放及国产外设后台首次识别边界。
/// 2026/12/28 08:47:00 Codex
/// </summary>
public sealed class VendorB5Tests
{
    private const string Wireless = "510601008A244EFF05010940000000000000000000";
    private const string Wired = "510601008A244EFF0501004A010000000000000000";
    private const string Cached = "510601008A244EFF05010140010000000000000000";
    private const ActiveOperation Read = ActiveOperation.BatteryRead;

    [Fact]
    public void MachenikeCapturedReplies()
    {
        var radio = MachenikePlugin.Parse(Convert.FromHexString(Wireless), false);
        var cable = MachenikePlugin.Parse(Convert.FromHexString(Wired), true);
        Assert.Equal(64, radio?.Percent);
        Assert.Equal(ChargingState.Discharging, radio?.Charging);
        Assert.Equal(74, cable?.Percent);
        Assert.Equal(ChargingState.Charging, cable?.Charging);
        Assert.Null(MachenikePlugin.Parse(Convert.FromHexString(Cached), false));
        Assert.Null(MachenikePlugin.Parse(Convert.FromHexString(Wired), false));
        Assert.Null(MachenikePlugin.Parse(Convert.FromHexString(Wireless), true));
        Assert.Null(MachenikePlugin.Parse(new byte[1001], false));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 7)]
    [InlineData(6, 18)]
    [InlineData(11, 101)]
    [InlineData(12, 2)]
    public void MachenikeRejectsInvalidFields(int offset, byte value)
    {
        var frame = Convert.FromHexString(Wireless);
        frame[offset] = value;
        Assert.Null(MachenikePlugin.Parse(frame, false));
    }

    [Fact]
    public void MachenikeRestrictsCommandAndLength()
    {
        static HidDeviceInfo Info(ushort pid, string mi, string product = "L7 Mix") => new()
        {
            DevicePath = $"HID#VID_248A&PID_{pid:X4}&MI_{mi}#test", VendorId = 0x248A, ProductId = pid,
            Product = product, UsagePage = 140, Usage = 1, InputReportLength = 33,
            OutputReportLength = 33, FeatureReportLength = 1001
        };
        var plugin = new MachenikePlugin();
        var radio = Info(0xFF4C, "01");
        var payload = new byte[20];
        payload[0] = 6;
        var request = new HidRequest(HidTransfer.SetFeature, 81, 21, payload);
        Assert.True(plugin.AllowsRequest(radio, Read, request));
        Assert.True(plugin.AllowsRequest(Info(0xFF4E, "02"), Read, new(HidTransfer.GetFeature, 81, 21, default)));
        Assert.False(plugin.AllowsRequest(radio, Read, request with { Length = 1001 }));
        Assert.False(plugin.AllowsRequest(radio, ActiveOperation.DpiRead, request));
        Assert.False(plugin.IsKnownMatchCandidate(Info(0xFF30, "01")));
        Assert.False(plugin.IsKnownMatchCandidate(Info(0xFF4C, "02")));
        Assert.False(plugin.IsKnownMatchCandidate(Info(0xFF4C, "01", "L7")));
        payload[0] = 7;
        Assert.False(plugin.AllowsRequest(radio, Read, request));
    }

    [Fact]
    public void SharedKeyboardCollectionDoesNotGrantGanssQuery()
    {
        static HidDeviceInfo Keyboard(string product) => new()
        {
            DevicePath = "HID#VID_05AC&PID_024F&MI_03#test", VendorId = 0x05AC, ProductId = 0x024F,
            Product = product, UsagePage = 0xFF60, Usage = 97, InputReportLength = 33,
            OutputReportLength = 33, OutputReportId = 0
        };
        var vk = Keyboard("VK99Pro Wireless Receiver");
        var gs = Keyboard("GS3108T-PRO 2.4G");
        var ganss = new GanssPlugin();
        Assert.True(new ValkyriePlugin().IsKnownMatchCandidate(vk));
        Assert.False(ganss.IsKnownMatchCandidate(vk));
        Assert.False(ganss.IsKnownMatchCandidate(Keyboard("Unknown")));
        Assert.True(ganss.IsKnownMatchCandidate(gs));
        var request = new HidRequest(HidTransfer.Output, 0, 33, GanssCodec.CreateQuery());
        Assert.False(ganss.AllowsRequest(vk, Read, request));
        Assert.True(ganss.AllowsRequest(gs, Read, request));
    }

    [Fact]
    public void LingbaoUsesOnlyRecordedFeatureSize()
    {
        static HidDeviceInfo Mouse(ushort length) => new()
        {
            DevicePath = "test", VendorId = 0x3151, ProductId = 0x402D, UsagePage = 0xFFFF,
            Usage = 2, FeatureReportLength = length
        };
        var plugin = new LingbaoPlugin();
        Assert.True(plugin.IsKnownMatchCandidate(Mouse(65)));
        Assert.False(plugin.IsKnownMatchCandidate(Mouse(1001)));
        Assert.False(plugin.AllowsRequest(Mouse(65), Read, new(HidTransfer.GetFeature, 0, 67, default)));
    }

    [Fact]
    public void ThunderobotAndLangtuAreSeparateCandidates()
    {
        var mouse = new HidDeviceInfo { DevicePath = "test", VendorId = 0x369B, ProductId = 0x0234,
            UsagePage = 0xFFA0, Usage = 2, InputReportLength = 64, OutputReportLength = 64, OutputReportId = 160 };
        var board = new HidDeviceInfo { DevicePath = @"\\?\hid#vid_0c45&pid_fefe&mi_03#test",
            Product = "Langtu T87-2.4G", VendorId = 0x0C45, ProductId = 0xFEFE, UsagePage = 0xFF60,
            Usage = 97, InputReportLength = 33, OutputReportLength = 33, OutputReportId = 0 };
        Assert.True(new ThunderobotPlugin().IsKnownMatchCandidate(mouse));
        Assert.False(new ThunderobotPlugin().IsKnownMatchCandidate(board));
        Assert.True(new LangtuT87Plugin().IsKnownMatchCandidate(board));
        Assert.False(new LangtuT87Plugin().IsKnownMatchCandidate(mouse));
    }

    [Theory]
    [InlineData(0x3917, "0000028F01", "00A1028F00004B", 75)]
    [InlineData(0x2708, "0000028F00", "00A1028F000140", 64)]
    [InlineData(0x3617, "00000002020083", "00A100020200830043", 67)]
    [InlineData(0x6817, "00000002020083", "00A200020200830128", 40)]
    public void GWolvesSyntheticFrames(ushort pid, string query, string reply, int expected)
    {
        var info = new HidDeviceInfo { DevicePath = "test", VendorId = 0x33E4, ProductId = pid,
            UsagePage = 65535, Usage = 1, FeatureReportLength = 65 };
        var bytes = Convert.FromHexString(query.PadRight(130, '0'));
        var request = new HidRequest(HidTransfer.SetFeature, 0, 65, bytes.AsMemory(1));
        var plugin = new GWolvesPlugin();
        Assert.True(plugin.AllowsRequest(info, Read, request));
        Assert.False(plugin.AllowsRequest(info, ActiveOperation.IdentityQuery, request));
        Assert.Null(GWolvesPlugin.Parse(pid, bytes));
        var frame = Convert.FromHexString(reply.PadRight(130, '0'));
        Assert.Equal(expected, GWolvesPlugin.Parse(pid, frame)?.Percent);
        Assert.Null(GWolvesPlugin.Parse(0x3817, frame));
        Assert.Null(GWolvesPlugin.Parse((ushort)(query.EndsWith("83") ? 0x3917 : 0x3617), frame));
        bytes[4] ^= 1;
        Assert.False(plugin.AllowsRequest(info, Read, request));
        frame[reply.Length / 2 - 1] = 0;
        Assert.Null(GWolvesPlugin.Parse(pid, frame));
    }
}
