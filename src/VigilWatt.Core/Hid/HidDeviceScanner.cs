using System.Runtime.InteropServices;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Hid;

/// <summary>
/// 功 能： 枚举当前在位的所有 HID 接口，收集元数据供插件匹配。
/// 2026/10/06 15:53:36 xliu
/// 路径未变时复用上次元数据，避免发现节拍反复 CreateFile（见 docs/project/code-flow.md §2.1）。
/// </summary>
public static class HidDeviceScanner
{
    private static readonly object CacheGate = new();
    private static readonly Dictionary<string, HidDeviceInfo> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>只列接口路径，**不开任何句柄**（<see cref="Scan"/> 在它为每个新路径读 caps 之前先拿清单）。</summary>
    public static string[] EnumeratePaths()
        => TryEnumeratePaths(out var paths) ? paths : Array.Empty<string>();

    private static bool TryEnumeratePaths(out string[] paths)
    {
        paths = Array.Empty<string>();
        var guid = NativeHid.GuidDeviceInterfaceHid;
        if (NativeHid.CM_Get_Device_Interface_List_SizeW(out uint size, ref guid, null,
                NativeHid.CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != 0)
            return false;
        if (size == 0) return true;

        var buffer = new char[size];
        if (NativeHid.CM_Get_Device_Interface_ListW(ref guid, null, buffer, size,
                NativeHid.CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != 0)
            return false;

        // 多字符串（double-null 结尾）
        paths = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return true;
    }

    public static List<HidDeviceInfo> Scan()
        => ScanEnumeration().Devices;

    public static HidEnumeration ScanEnumeration()
    {
        var list = new List<HidDeviceInfo>();
        var meta = new List<string>();
        if (!TryEnumeratePaths(out var paths))
            return new HidEnumeration(list, Array.Empty<string>(), IsComplete: false);
        if (paths.Length == 0)
        {
            lock (CacheGate) Cache.Clear();
            return new HidEnumeration(list, paths, IsComplete: true);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        lock (CacheGate)
        {
            foreach (var path in paths)
            {
                seen.Add(path);
                if (Cache.TryGetValue(path, out var cached))
                {
                    list.Add(cached);
                    continue;
                }

                try
                {
                    var info = Inspect(path, meta);
                    if (info == null) continue;
                    Cache[path] = info;
                    list.Add(info);
                }
                catch
                {
                    // 个别接口打不开不影响整体枚举
                }
            }

            if (Cache.Count != seen.Count)
            {
                foreach (var key in Cache.Keys.Where(k => !seen.Contains(k)).ToList())
                    Cache.Remove(key);
            }
        }

        // 明细只在设备集合变化时打，去重交给 Log.InfoOnChange（见 docs/dev/logging.md）。
        var signature = SignatureOf(list);
        if (Log.InfoOnChange("hid-scan-signature", signature,
                $"HID 扫描完成，共 {list.Count} 个接口（设备集合有变化，明细见 Debug 档）"))
        {
            foreach (var m in meta) Log.Debug(m);
            foreach (var d in list) Log.Debug("  " + d);
        }
        return new HidEnumeration(list, paths, IsComplete: true);
    }

    /// <summary>当前 HID 接口集合指纹（不含路径）：设备集合变化判定与后台匹配范围升级共用。</summary>
    public static string SignatureOf(IReadOnlyList<HidDeviceInfo> devices) =>
        string.Join("|", devices
            .Select(d => $"{d.VendorId:X4}:{d.ProductId:X4}:{d.UsagePage:X4}:{d.Usage:X4}:{d.InputReportLength}:{d.OutputReportLength}:{d.FeatureReportLength}")
            .OrderBy(s => s, StringComparer.Ordinal));

    private static HidDeviceInfo? Inspect(string path, List<string> meta)
    {
        // 元数据只需零访问权限；申请读写会漏掉雷蛇等受系统保护的鼠标集合。
        var handle = NativeHid.CreateFileW(
            path,
            0,
            NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
            IntPtr.Zero, NativeHid.OPEN_EXISTING, 0, IntPtr.Zero);

        using var safe = handle;
        if (safe.IsInvalid) return null;

        var attrs = new NativeHid.HIDD_ATTRIBUTES { Size = Marshal.SizeOf<NativeHid.HIDD_ATTRIBUTES>() };
        if (!NativeHid.HidD_GetAttributes(safe, ref attrs)) return null;

        ushort usagePage = 0, usage = 0;
        ushort inLen = 0, outLen = 0, featLen = 0;
        byte? outReportId = null;
        int capsStatus = -1;
        bool preparsedOk = NativeHid.HidD_GetPreparsedData(safe, out var preparsed);
        if (preparsedOk)
        {
            try
            {
                var caps = new NativeHid.HIDP_CAPS();
                // HidP_GetCaps 返回 NTSTATUS，成功码是 0x00110000 而不是 0
                const int HIDP_STATUS_SUCCESS = 0x00110000;
                capsStatus = NativeHid.HidP_GetCaps(preparsed, ref caps);
                if (capsStatus == HIDP_STATUS_SUCCESS)
                {
                    usagePage = caps.UsagePage;
                    usage = caps.Usage;
                    inLen = caps.InputReportByteLength;
                    outLen = caps.OutputReportByteLength;
                    featLen = caps.FeatureReportByteLength;
                    // 输出集合优先；没有则退回输入集合（Report ID 是全局项，同接口共用）
                    outReportId = NativeHid.ReadReportId(preparsed, NativeHid.HIDP_REPORT_TYPE.HidP_Output)
                               ?? NativeHid.ReadReportId(preparsed, NativeHid.HIDP_REPORT_TYPE.HidP_Input);
                }
            }
            finally
            {
                NativeHid.HidD_FreePreparsedData(preparsed);
            }
        }
        meta.Add($"HID 元数据 {attrs.VendorID:X4}/{attrs.ProductID:X4}: preparsed={preparsedOk} capsStatus=0x{capsStatus:X8}");

        return new HidDeviceInfo
        {
            DevicePath = path,
            VendorId = attrs.VendorID,
            ProductId = attrs.ProductID,
            Version = attrs.VersionNumber,
            UsagePage = usagePage,
            Usage = usage,
            InputReportLength = inLen,
            OutputReportLength = outLen,
            FeatureReportLength = featLen,
            OutputReportId = outReportId,
            Product = GetString(safe, NativeHid.HidD_GetProductString) ?? "",
            Manufacturer = GetString(safe, NativeHid.HidD_GetManufacturerString) ?? "",
            // 序列号是"同一只设备的多条接口是不是同一台物理设备"的唯一可靠判据：
            // 同一只 F2 的无线接收器（FB56）与插线接口（FB57）报同一个 SN。
            // 不读它 → VgnDevicePairing 的配对永远不成立 → 同一只鼠标在列表里两行。
            // 设备不提供序列号时返回空串（不是 null），调用方按"缺失"处理，不当读失败。
            SerialNumber = GetString(safe, NativeHid.HidD_GetSerialNumberString) ?? "",
        };
    }

    private static string? GetString(
        Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        Func<Microsoft.Win32.SafeHandles.SafeFileHandle, char[], uint, bool> api)
    {
        var buffer = new char[126];
        return api(handle, buffer, (uint)(buffer.Length * 2)) ? new string(buffer).TrimEnd('\0') : null;
    }
}

/// <summary>完整接口枚举快照；元数据读取可缺项，但 <see cref="Paths"/> 只在系统枚举成功时有效。</summary>
public readonly record struct HidEnumeration(
    List<HidDeviceInfo> Devices,
    IReadOnlyList<string> Paths,
    bool IsComplete);
