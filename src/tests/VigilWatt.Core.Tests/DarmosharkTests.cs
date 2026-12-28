using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Darmoshark;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 使用 #152 描述符及构造的 Feature 应答验证共用接收器隔离。
/// 2026/12/28 08:38:00 Codex
/// </summary>
public sealed class DarmosharkTests
{
    private const string Bond = "5103008A2412FF01";
    private const string Status = "510601008A2412FF00000049";

    [Theory]
    [InlineData(Bond, Status, 73, 2)]
    [InlineData("5103008A2410FF01", Status, null, 1)]
    [InlineData("5103008A2412FF00", Status, null, 1)]
    [InlineData(Bond, "510601008A2418FF00000049", null, 2)]
    [InlineData(Bond, "510600008A2412FF00000049", null, 2)]
    [InlineData(Bond, "510601008A2412FF00000065", null, 2)]
    public void BothRepliesMustIdentifyM3(string bond, string status, int? expected, int count)
    {
        List<string> commands = [];
        var result = DarmosharkPlugin.Read(bytes => { commands.Add(Convert.ToHexString(bytes)); return true; },
            () => Convert.FromHexString((commands.Count == 1 ? bond : status).PadRight(2002, '0')), () => null);
        Assert.Equal(expected, result);
        Assert.Equal(new[] { "03", "06" }.Take(count), commands);
    }

    [Fact]
    public void DisconnectStopsBeforeReadingFeature()
        => Assert.Null(DarmosharkPlugin.Read(_ => true, () => throw new InvalidOperationException(),
            () => Convert.FromHexString("54E402")));

    [Fact]
    public void ReceiverDoesNotAuthorizeOtherOperations()
    {
        var info = new HidDeviceInfo
        {
            DevicePath = "HID#VID_248A&PID_FF30&MI_01#test", VendorId = 0x248A, ProductId = 0xFF30,
            UsagePage = 140, Usage = 1, InputReportLength = 33, OutputReportLength = 33,
            OutputReportId = 178, FeatureReportLength = 1001, Manufacturer = "Darmoshark", Product = "RF Dongle"
        };
        var plugin = new DarmosharkPlugin();
        var request = new HidRequest(HidTransfer.SetFeature, 81, 1001, new byte[] { 3 });
        const ActiveOperation op = ActiveOperation.BatteryRead;
        Assert.True(plugin.AllowsRequest(info, op, request));
        Assert.False(plugin.AllowsRequest(info, ActiveOperation.DpiRead, request));
        Assert.False(plugin.AllowsRequest(info, op, request with { Id = 82 }));
        Assert.False(plugin.AllowsRequest(info, op, request with { Data = new byte[] { 7 } }));
    }
}
