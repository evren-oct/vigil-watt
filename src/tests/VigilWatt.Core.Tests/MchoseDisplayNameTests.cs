using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从设备显示名只取官方型号或官方 HID 产品名，不加品牌前缀/接收器后缀。
/// 2026/12/15 12:00:00 20211
/// </summary>
public sealed class MchoseDisplayNameTests
{
    [Theory]
    [InlineData(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13, "G87")]
    [InlineData(0x3837, 0x201B, 0xFF02, 0x0002, 20, 20, 0, 0x13, "G87 V2")]
    [InlineData(0x3837, 0x100A, 0xFF00, 0x0002, 65, 65, 0, 0x11, "A7 V2 Pro")]
    [InlineData(0x3837, 0x100C, 0xFF01, 0x0001, 0, 0, 21, 0x00, "A5 V2 Ultra")]
    [InlineData(0x3837, 0x4245, 0xFF01, 0x0010, 65, 65, 0, 0x00, "G3 V2")]
    [InlineData(0x3837, 0x2029, 0xFF80, 0x0001, 64, 64, 0, 0x4D, "G87 V3")]
    [InlineData(0x3837, 0x2025, 0xFF80, 0x0001, 64, 64, 0, 0x4D, "G98 V3")]
    [InlineData(0x3837, 0x2023, 0xFF80, 0x0001, 64, 64, 0, 0x4D, "K87 V3")]
    [InlineData(0x3837, 0x1001, 0xFF01, 0x0001, 0, 0, 21, 0x11, "K7 Ultra")]
    public void ResolvedModelsUseOfficialNameWithoutPrefixOrSuffix(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId, string expected)
    {
        var plugin = new MchosePlugin();
        var info = Info(vid, pid, page, usage, input, output, feature, reportId,
            "MCHOSE 2.4G Wireless");
        Assert.Equal(expected, plugin.DisplayNameForTest(info));
    }

    [Theory]
    [InlineData(0x291D, 0x385D, 0xFF90, 0x0001, 64, 64, 0, 0x55,
        @"\\?\hid#vid_291d&pid_385d&mi_00&col05#test", "V9 Pro")]
    [InlineData(0x3837, 0x6045, 0xFF90, 0x0001, 64, 64, 0, 0x55,
        @"\\?\hid#vid_3837&pid_6045&mi_00&col05#test", "X9")]
    public void HeadsetModelsUseOfficialName(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId,
        string path, string expected)
    {
        var plugin = new MchosePlugin();
        var info = Info(vid, pid, page, usage, input, output, feature, reportId,
            "MCHOSE 2.4G Wireless", path);
        Assert.Equal(expected, plugin.DisplayNameForTest(info));
    }

    [Theory]
    [InlineData(0x3837, 0x3033, 0xFF31, 0x0074, 65, 65, 0, 0x00, "MCHOSE 2.4G Wireless")]
    [InlineData(0x3837, 0x1015, 0xFF80, 0x0001, 64, 64, 0, 0x4D, "MCHOSE 2.4G Wireless")]
    [InlineData(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D, "MCHOSE 8K Wireless")]
    [InlineData(0x3837, 0x1014, 0xFF01, 0x0001, 64, 64, 0, 0x4D, "MCHOSE 2.4G Wireless")]
    public void UnresolvedOrGenericDonglesUseOfficialProductName(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId, string product)
    {
        var plugin = new MchosePlugin();
        var info = Info(vid, pid, page, usage, input, output, feature, reportId, product);
        Assert.Equal(product, plugin.DisplayNameForTest(info));
    }

    [Fact]
    public void EmptyProductFallsBackToVidPid()
    {
        var plugin = new MchosePlugin();
        var info = Info(0x3837, 0x1015, 0xFF80, 0x0001, 64, 64, 0, 0x4D, "");
        Assert.Equal("VID_3837&PID_1015", plugin.DisplayNameForTest(info));
    }

    [Fact]
    public void SharedFingerprintUsesProductBeforeAckAndModelAfterAck()
    {
        var plugin = new MchosePlugin();
        var info = Info(0x3554, 0xFA09, 0xFF02, 0x0002, 20, 20, 0, 0x13,
            "MCHOSE 2.4G Wireless");
        using var handle = new HidDeviceHandle(info, new MemoryStream());

        Assert.Equal("MCHOSE 2.4G Wireless", plugin.DisplayNameForTest(info));
        plugin.CacheForTest.SetModel(handle, "G75 Pro");
        Assert.Equal("G75 Pro", plugin.DisplayNameForTest(handle));
    }

    [Fact]
    public void HandleOverloadUsesTransportDisplayNameForExactTransport()
    {
        var plugin = new MchosePlugin();
        var g87 = Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13, "MCHOSE 2.4G Wireless");
        using var g87Handle = new HidDeviceHandle(g87, new MemoryStream());
        Assert.Equal("G87", plugin.DisplayNameForTest(g87Handle));

        var g87v2 = Info(0x3837, 0x201B, 0xFF02, 0x0002, 20, 20, 0, 0x13, "MCHOSE 2.4G Wireless");
        using var g87v2Handle = new HidDeviceHandle(g87v2, new MemoryStream());
        Assert.Equal("G87 V2", plugin.DisplayNameForTest(g87v2Handle));
    }

    [Fact]
    public void ReportedUnresolvedUsesOfficialProductName()
    {
        var plugin = new MchosePlugin();
        var info = Info(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D,
            "MCHOSE 8K Wireless");
        using var handle = new HidDeviceHandle(info, new MemoryStream());
        plugin.CacheForTest.SetReported(handle, new MchoseReportedIdentity(0x3837, 0x9999));
        Assert.Equal("MCHOSE 8K Wireless", plugin.DisplayNameForTest(handle));
    }

    [Fact]
    public void ReceiverIdentityDoesNotExposeModelAsSystemLabel()
    {
        var plugin = new MchosePlugin();
        var receiver = plugin.ReceiverIdentityForTest(
            Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13, "MCHOSE 2.4G Wireless"));
        Assert.NotNull(receiver);
        Assert.Equal("dongle-wireless", receiver.Value.Role);
        Assert.Null(receiver.Value.DisplayName);
    }

    private static HidDeviceInfo Info(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId,
        string product, string? path = null)
        => new()
        {
            DevicePath = path ?? $"test-{vid:X4}-{pid:X4}-{page:X4}-{usage:X4}-{input}-{output}-{feature}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = input,
            OutputReportLength = output,
            FeatureReportLength = feature,
            OutputReportId = reportId,
            Product = product,
        };
}
