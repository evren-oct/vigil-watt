using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Incott;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 回放 #127 真机帧并构造错误接口、旧回显和中断。
/// 2026/12/28 08:35:00 Codex
/// </summary>
public sealed class IncottTests
{
    private const string Model = "098F01020100F00000";
    private const string Status = "09894301000100015A";

    [Theory]
    [InlineData(Status, 67)]
    [InlineData("098944010000000100", 68)]
    [InlineData("09894301000100005A", null)]
    [InlineData("09896501000100015A", null)]
    [InlineData("08894301000100015A", null)]
    [InlineData("098943", null)]
    public void Replay(string frame, int? expected)
    {
        Queue<string> frames = new([Model, Model, frame]);
        List<string> sent = [];
        var result = IncottPlugin.Read(bytes => { sent.Add(Convert.ToHexString(bytes)); return true; },
            () => Convert.FromHexString(frames.Dequeue()), _ => { });
        Assert.Equal(expected, result);
        Assert.Equal(new[] { "8F00000000000000", "8900000000000000" }, sent);
    }

    [Theory]
    [InlineData("098F01030100F00000", 1)]
    [InlineData(Status, 3)]
    public void WrongModelOrStaleEchoStopsBeforeBattery(string frame, int expectedReads)
    {
        int sends = 0, reads = 0;
        Assert.Null(IncottPlugin.Read(_ => ++sends == 1,
            () => { reads++; return Convert.FromHexString(frame); }, _ => { }));
        Assert.Equal(1, sends);
        Assert.Equal(expectedReads, reads);
    }

    [Fact]
    public void DeniedSecondSendDoesNotReadStatus()
    {
        int sends = 0, reads = 0;
        Assert.Null(IncottPlugin.Read(_ => ++sends == 1,
            () => { reads++; return Convert.FromHexString(Model); }, _ => { }));
        Assert.Equal(2, sends);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void OnlyRecordedInterfaceAndExactBatteryCommands()
    {
        static HidDeviceInfo Info(string col = "02", ushort pid = 0x522C, ushort length = 9) => new()
        {
            DevicePath = $"HID#VID_093A&PID_{pid:X4}&MI_02&Col{col}#test", VendorId = 0x093A,
            ProductId = pid, UsagePage = 0xFF05, Usage = 1, FeatureReportLength = length,
            InputReportLength = 33, OutputReportLength = 33, OutputReportId = 9,
            Manufacturer = "PIXART", Product = "Wireless Gaming Mouse"
        };
        var plugin = new IncottPlugin();
        var request = new HidRequest(HidTransfer.SetFeature, 9, 9, Convert.FromHexString("8900000000000000"));
        const ActiveOperation op = ActiveOperation.IdentityQuery;
        using var handle = new HidDeviceHandle(Info(), new MemoryStream());
        Assert.False(plugin.AllowsRequest(handle, ActiveOperation.BatteryRead, request));
        Assert.False(plugin.AllowsRequest(Info(), ActiveOperation.BatteryRead, request));
        Assert.False(plugin.AllowsRequest(Info(), ActiveOperation.IdentityQuery, request));
        request = request with { Data = Convert.FromHexString("8F00000000000000") };
        Assert.True(plugin.AllowsRequest(Info(), ActiveOperation.IdentityQuery, request));
        Assert.True(plugin.AllowsRequest(Info(), op, new(HidTransfer.GetFeature, 9, 9, default)));
        Assert.False(plugin.AllowsRequest(Info("01"), op, request));
        Assert.False(plugin.AllowsRequest(Info(length: 0), op, request));
        Assert.False(plugin.AllowsRequest(Info(pid: 0x622C), op, request));
        Assert.False(plugin.AllowsRequest(Info(), ActiveOperation.DpiRead, request));
        Assert.False(plugin.AllowsRequest(Info(), op, request with { Length = 8 }));
        Assert.False(plugin.AllowsRequest(Info(), op, request with { Data = new byte[8] }));
    }

    [Fact]
    public void DistinguishReplacementFromExhaustionAndRevocation()
    {
        int confirmed = 0, exhausted = 0, replaced = 0;
        int? Run(string data, bool sent) => IncottPlugin.Read(_ => sent, () => Convert.FromHexString(data),
            _ => { }, () => confirmed++, () => exhausted++, () => replaced++);
        Assert.Null(Run(Status, false));
        Assert.Equal((0, 0, 0), (confirmed, exhausted, replaced));
        Assert.Null(Run(Status, true));
        Assert.Equal((0, 1, 0), (confirmed, exhausted, replaced));
        Assert.Null(Run("098F01030100F00000", true));
        Assert.Equal((0, 1, 1), (confirmed, exhausted, replaced));
        Assert.Null(Run(Model, true));
        Assert.Equal((1, 2, 1), (confirmed, exhausted, replaced));
    }
}
