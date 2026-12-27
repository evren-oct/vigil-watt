using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Logitech;

/// <summary>
/// 功 能： 为同一物理接口选择发现通道，保留短集合的设备 ID。
/// 2026/12/26 16:20:00 Codex
/// </summary>
internal static class HidppDiscovery
{
    internal readonly record struct Route(HidDeviceInfo Primary, HidDeviceInfo? Alternate);

    public static IEnumerable<Route> Plan(IReadOnlyList<HidDeviceInfo> candidates)
    {
        var peers = candidates.Select(d => (d.VendorId, d.ProductId, d.OutputReportLength)).ToArray();
        foreach (var info in candidates)
        {
            var pid = info.ProductId;
            var receiver = HidppCatalog.FindReceiver(pid);
            if (receiver?.AllowLongRetry != true && HidppCatalog.FindDirect(pid) == null)
            {
                if (!HidppCodec.ShouldSkipInterface(info.VendorId, pid, info.OutputReportLength,
                        peers, HidppCatalog.ReportPreference(pid)))
                    yield return new(info, null);
                continue;
            }

            if (!IsChannel(info, false) && !IsChannel(info, true)) continue;
            string? key = InterfaceKey(info.DevicePath);
            var group = candidates.Where(d => d.VendorId == info.VendorId && d.ProductId == pid
                && InterfaceKey(d.DevicePath) == key).ToArray();
            var shorts = group.Where(d => IsChannel(d, false)).ToArray();
            var longs = group.Where(d => IsChannel(d, true)).ToArray();
            if (receiver == null)
            {
                if (ReferenceEquals(info, longs.FirstOrDefault() ?? shorts.FirstOrDefault()))
                    yield return new(info, null);
                continue;
            }
            if (shorts.Length == 0)
            {
                if (IsChannel(info, true)) yield return new(info, null);
                continue;
            }
            if (!IsChannel(info, false)) continue;
            // 路径未知、同组有歧义、序列号矛盾时仍只用默认通道。
            var alternate = key != null && shorts.Length == 1 && longs.Length == 1
                && info.OutputReportId == HidppCodec.ShortReportId
                && longs[0].OutputReportId == HidppCodec.LongReportId
                && info.SerialNumber == longs[0].SerialNumber ? longs[0] : null;
            yield return new(info, alternate);
        }
    }

    private static bool IsChannel(HidDeviceInfo info, bool useLong)
    {
        int size = useLong ? HidppCodec.LongReportLength : 7;
        byte id = useLong ? HidppCodec.LongReportId : HidppCodec.ShortReportId;
        return info.UsagePage == LogitechPlugin.VendorUsagePage && info.Usage == (useLong ? 2 : 1)
            && info.InputReportLength == size && info.OutputReportLength == size
            && (info.OutputReportId is null or 0 || info.OutputReportId == id);
    }

    // 仅去掉 ColXX 和末尾集合序号，保留 MI 与完整实例前缀，不能用去端口的 StableDeviceKey。
    internal static string? InterfaceKey(string path)
    {
        var parts = path.ToUpperInvariant().Split('#');
        if (parts.Length != 4 || parts[0] != @"\\?\HID") return null;
        var hw = parts[1].Split('&');
        var instance = parts[2].Split('&');
        if (hw.Length != 4 || !hw[0].StartsWith("VID_", StringComparison.Ordinal)
            || !hw[1].StartsWith("PID_", StringComparison.Ordinal)
            || hw[0].Length != 8 || hw[1].Length != 8
            || !hw[0][4..].All(Uri.IsHexDigit) || !hw[1][4..].All(Uri.IsHexDigit)
            || !hw[2].StartsWith("MI_", StringComparison.Ordinal)
            || hw[2].Length != 5 || !hw[2][3..].All(Uri.IsHexDigit)
            || !hw[3].StartsWith("COL", StringComparison.Ordinal)
            || hw[3].Length != 5 || !hw[3][3..].All(Uri.IsHexDigit)
            || instance.Length != 4 || instance[3].Length != 4
            || instance.Any(s => s.Length == 0 || !s.All(Uri.IsHexDigit))) return null;
        return $"{string.Join("&", hw[..3])}#{string.Join("&", instance[..3])}#{parts[3]}";
    }

    internal static bool NextUsesLong(bool hasPair, bool usingLong, bool triedLong,
        int capacity, int silentSlots, bool permitted)
        => hasPair && !usingLong && !triedLong && permitted && capacity > 0 && silentSlots == capacity;
}
