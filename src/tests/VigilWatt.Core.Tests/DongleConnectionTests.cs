using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.TurtleBeach;
using VigilWatt.Core.Plugins.Valkyrie;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 接收器型插件的连接方式推断：认领的就是 2.4G 接收器的厂商通道，链路按结构推断为 2.4G，
/// 来源必须是 Inferred（设备没有自报链路），非候选接口不得给值。
/// 2026/12/30 瓦尔基里 VK99 与乌龟海岸 Stealth 600 此前都显示"未知"。
/// </summary>
public sealed class DongleConnectionTests
{
    private static HidDeviceInfo Vk99(string product = "VK99Pro Wireless Receiver", ushort page = 0xFF60) => new()
    {
        DevicePath = @"\\?\hid#vid_05ac&pid_024f&mi_03#test#{4d1e55b2-f16f-11cf-88cb-001111000030}",
        Product = product, VendorId = 0x05AC, ProductId = 0x024F,
        UsagePage = page, Usage = 0x0061, InputReportLength = 33, OutputReportLength = 33, OutputReportId = 0,
    };

    private static HidDeviceInfo Stealth600(ushort page = 0xFF13) => new()
    {
        DevicePath = @"\\?\hid#vid_10f5&pid_2275&mi_03&col02#test#{4d1e55b2-f16f-11cf-88cb-001111000030}",
        Product = "Stealth 600X Gen 3", VendorId = 0x10F5, ProductId = 0x2275,
        UsagePage = page, Usage = 0x0001, InputReportLength = 62, OutputReportLength = 62, OutputReportId = 0x06,
    };

    [Fact]
    public void Valkyrie_ReceiverChannelInferredAs24G()
    {
        var connection = new ValkyriePlugin().ConnectionForTest(Vk99());
        Assert.Equal(ConnectionKind.Wireless24G, connection.Value);
        Assert.Equal(TelemetrySource.Inferred, connection.Source);   // 不是设备上报
        Assert.True(connection.HasValue);
        Assert.Equal("2.4G", DeviceConnectionInfo.Label(connection, DeviceSource.Hid24G));
    }

    [Fact]
    public void Valkyrie_NonCandidateStaysUnknown()
    {
        // 同 VID/PID 的别家键盘 / RGB 通道：没被认领就不能给链路
        Assert.False(new ValkyriePlugin().ConnectionForTest(Vk99("GANSS GS3104T-Pro")).HasValue);
        Assert.False(new ValkyriePlugin().ConnectionForTest(Vk99(page: 0xFF59)).HasValue);
    }

    [Fact]
    public void TurtleBeach_ReceiverChannelInferredAs24G()
    {
        var connection = new TurtleBeachPlugin().ConnectionForTest(Stealth600());
        Assert.Equal(ConnectionKind.Wireless24G, connection.Value);
        Assert.Equal(TelemetrySource.Inferred, connection.Source);
        Assert.Equal("2.4G", DeviceConnectionInfo.Label(connection, DeviceSource.Hid24G));
    }

    [Fact]
    public void TurtleBeach_ConsumerControlCollectionStaysUnknown()
    {
        Assert.False(new TurtleBeachPlugin().ConnectionForTest(Stealth600(page: 0x000C)).HasValue);
    }
}
