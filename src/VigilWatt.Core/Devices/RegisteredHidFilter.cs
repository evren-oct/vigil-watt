using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Devices;

/// <summary>
/// 功 能： 后台扫描的 HID 匹配范围过滤：默认只把已登记的 VID:PID 交给插件。
/// 2026/12/20 12:20:00 20211
/// 按 VID:PID 而不是路径登记：同一台设备换 USB 口后路径会变，VID:PID 不变。
/// </summary>
public static class RegisteredHidFilter
{
    /// <summary>设备登记键：大写 4 位十六进制 VID:PID（如 <c>3837:1001</c>）。</summary>
    public static string KeyOf(ushort vendorId, ushort productId) => $"{vendorId:X4}:{productId:X4}";

    public static string KeyOf(HidDeviceInfo info) => KeyOf(info.VendorId, info.ProductId);

    /// <summary>只保留 VID:PID 已登记的接口；保持原顺序。</summary>
    public static List<HidDeviceInfo> Filter(
        IReadOnlyList<HidDeviceInfo> devices,
        IReadOnlySet<string> registeredKeys,
        IReadOnlySet<string>? evidencePaths = null)
    {
        var list = new List<HidDeviceInfo>(devices.Count);
        foreach (var device in devices)
        {
            if (registeredKeys.Contains(KeyOf(device))
                || evidencePaths?.Contains(device.DevicePath) == true) list.Add(device);
        }
        return list;
    }
}
