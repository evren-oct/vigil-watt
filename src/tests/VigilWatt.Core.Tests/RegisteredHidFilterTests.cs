using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 后台扫描只匹配已登记 HID 设备的过滤规则回归测试。
/// 2026/12/20 12:25:00 20211
/// </summary>
public sealed class RegisteredHidFilterTests
{
    private static HidDeviceInfo Device(ushort vid, ushort pid, string path) => new()
    {
        DevicePath = path,
        VendorId = vid,
        ProductId = pid,
    };

    [Fact]
    public void KeyOf_使用大写四位VIDPID()
    {
        Assert.Equal("046D:C548", RegisteredHidFilter.KeyOf(0x046D, 0xC548));
        Assert.Equal("0001:0002", RegisteredHidFilter.KeyOf(1, 2));
    }

    [Fact]
    public void Filter_只保留已登记VIDPID且保持顺序()
    {
        var devices = new[]
        {
            Device(0x3837, 0x1001, "a"),
            Device(0x046D, 0xC548, "b"),
            Device(0x1234, 0x5678, "c"),
        };
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "3837:1001", "046D:C548" };

        var filtered = RegisteredHidFilter.Filter(devices, keys);

        Assert.Equal(new[] { "a", "b" }, filtered.Select(d => d.DevicePath));
    }

    [Fact]
    public void Filter_登记表为空时全部不匹配()
    {
        var devices = new[] { Device(0x3837, 0x1001, "a") };

        Assert.Empty(RegisteredHidFilter.Filter(devices, new HashSet<string>()));
    }

    [Fact]
    public void 默认设置开启仅刷新时全量匹配()
    {
        var settings = new AppSettings();

        Assert.True(settings.OnlyMatchRegisteredDevices);
        Assert.Empty(settings.RegisteredHidDevices);
    }
}
