using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Betop;

/// <summary>
/// 功 能： 北通身份归一——只认目录显式声明的 group，精英版还需要相同序列号。
/// 2026/10/25 17:45:16 lym18
/// 2026/11/16 12:00:00 20211 改为目录 group 驱动；不按系列合并、不跨 VID 合并，取舍见 docs/hardware/brands/betop.md §1.8.2。
/// </summary>
internal static class BetopDeviceIdentity
{
    internal const string Kp20EbGroup = "kunpeng20eb";

    /// <summary>经典款保留原 ID。精英版仅按同一序列号归一，缺失时回退路径哈希。</summary>
    public static string? GroupId(ProtocolEngine engine, HidDeviceInfo info, string pluginPrefix)
    {
        var entry = engine.DeviceOf(info);
        if (entry is null || string.IsNullOrWhiteSpace(entry.Group) || !engine.Matches(info)) return null;
        if (entry.Group == Kp20EbGroup)
        {
            if (SerialOf(info) is not { } serial) return null;
            return $"{pluginPrefix}:{entry.Group}:{PluginUtils.StableHash(serial)}";
        }
        return $"{pluginPrefix}:{entry.Group.Trim()}";
    }

    private static string? SerialOf(HidDeviceInfo info)
    {
        var serial = info.SerialNumber.Trim();
        return serial.Length == 0 || serial.All(c => c == '0') ? null : serial;
    }

    // 只有同一序列号恰好对应一条有效有线接口和一条接收器接口时，才让有线接管。
    internal static IReadOnlyCollection<string> ReceiversWithCable(ProtocolEngine engine, IReadOnlyList<HidDeviceInfo> devices)
    {
        var pairs = devices.Where(d => engine.DeviceOf(d)?.Group == Kp20EbGroup && engine.Matches(d))
            .GroupBy(SerialOf);
        var skip = new List<string>();
        foreach (var pair in pairs)
        {
            if (pair.Key is null || pair.Count() != 2) continue;
            var receiver = pair.FirstOrDefault(d => engine.DeviceOf(d) is { Wired: false });
            if (receiver is null) continue;
            var cablePid = engine.DeviceOf(receiver)!.PairedPid;
            if (pair.Any(d => d.ProductId == cablePid)) skip.Add(receiver.DevicePath);
        }
        return skip;
    }
}
