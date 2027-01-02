using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using VigilWatt.Core.Plugins;

namespace VigilWatt.Core.XInput;

internal enum XInputBus
{
    Unknown,
    Usb,
    Bluetooth,
}

/// <summary>PnP 设备树里一个由 XInput 类驱动接管的设备节点（Xbox 协议手柄本体或其 2.4G 接收器）。</summary>
internal sealed record XInputDeviceNode(
    string InstanceId, ushort VendorId, ushort ProductId, string? SerialNumber, string Description, XInputBus Bus)
{
    /// <summary>稳定设备 Id 片段：VID:PID + 实例 ID 哈希（同一只手柄换 USB 口，有序列号的设备实例 ID 不变）。</summary>
    public string Key => $"{VendorId:X4}:{ProductId:X4}:{PluginUtils.StableHash(InstanceId)}";

    /// <summary>总线自报的产品串；缺失或为空时退回通用名。</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Description) ? "Xbox 手柄" : Description.Trim();
}

/// <summary>
/// 功 能： 枚举 PnP 设备树里由 XInput 类驱动接管的设备节点，给 XInput 槽位补上 XInput 自己不给的 VID/PID/产品串/总线。
/// 2026/12/31 G7 Pro 接收器（3537:1004，XGIP10，无任何 HID 接口）只能走这条路。
/// 驱动服务：dc1-controller（Win11 "Xbox Gaming Device"）/ xboxgip（Xbox One/Series GIP）/ xusb22（Xbox 360 XUSB）。
/// </summary>
internal static class XInputDeviceNodes
{
    private const uint DIGCF_PRESENT = 0x2;
    private const uint DIGCF_ALLCLASSES = 0x4;
    private const uint DEVPROP_TYPE_STRING = 0x12;
    private const uint DEVPROP_TYPE_STRING_LIST = 0x2012;

    private static readonly IntPtr InvalidHandle = new(-1);

    private static readonly HashSet<string> Services = new(StringComparer.OrdinalIgnoreCase)
    {
        "dc1-controller", "xboxgip", "xusb22",
    };

    private static readonly Regex VidPidRegex = new(
        @"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})", RegexOptions.Compiled);

    /// <summary>
    /// DEVPKEY_Device_Service = {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 6（devpkey.h）。
    /// 注意与 BusReportedDeviceDesc 不同 fmtid：同用 540B947E 的 6 号读到的是一个 BOOLEAN 属性，服务名永远为空，
    /// 节点就一个都匹配不上（2026-12-31 真机踩过）。
    /// </summary>
    internal static readonly DevPropKey ServiceKey = new() { FmtId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 6 };

    /// <summary>DEVPKEY_Device_BusReportedDeviceDesc = {540B947E-8B40-45BC-A8A2-6A0B894CBDA2}, 4</summary>
    internal static readonly DevPropKey BusReportedDescKey = new() { FmtId = new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), Pid = 4 };

    [StructLayout(LayoutKind.Sequential)]
    internal struct DevPropKey
    {
        public Guid FmtId;
        public uint Pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref DevPropKey propertyKey, out uint propertyType, byte[]? propertyBuffer, uint propertyBufferSize,
        out uint requiredSize, uint flags);

    [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    /// <summary>节点属性在 5 秒内复用：手柄开机/关机只影响 XInput 槽位，设备树本身很少变。</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private static readonly object CacheLock = new();
    private static IReadOnlyList<XInputDeviceNode>? _cache;
    private static DateTimeOffset _cacheAt;

    public static IReadOnlyList<XInputDeviceNode> Read()
    {
        lock (CacheLock)
        {
            if (_cache != null && DateTimeOffset.Now - _cacheAt < CacheTtl) return _cache;
            _cache = ReadUncached();
            _cacheAt = DateTimeOffset.Now;
            return _cache;
        }
    }

    private static List<XInputDeviceNode> ReadUncached()
    {
        var nodes = new List<XInputDeviceNode>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == IntPtr.Zero || set == InvalidHandle) return nodes;

        try
        {
            var did = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var sb = new StringBuilder(1024);

            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref did); i++)
            {
                sb.Clear();
                if (!SetupDiGetDeviceInstanceIdW(set, ref did, sb, (uint)sb.Capacity, out _)) continue;
                string instanceId = sb.ToString();

                // 服务属性既可能是 STRING 也可能是 STRING_LIST（多服务）
                var service = ReadString(set, ref did, ServiceKey);
                if (service == null || !Services.Contains(service.Split('\0')[0])) continue;

                var match = VidPidRegex.Match(instanceId);
                if (!match.Success) continue;

                ushort vid = Convert.ToUInt16(match.Groups[1].Value, 16);
                ushort pid = Convert.ToUInt16(match.Groups[2].Value, 16);
                string? serial = SerialFromInstanceId(instanceId);
                string description = ReadString(set, ref did, BusReportedDescKey) ?? "";
                nodes.Add(new XInputDeviceNode(instanceId, vid, pid, serial, description, BusFromInstanceId(instanceId)));
            }
        }
        catch
        {
            // 枚举失败按"没读到"处理，绝不影响其他通道
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }

        nodes.Sort((a, b) => string.Compare(a.InstanceId, b.InstanceId, StringComparison.OrdinalIgnoreCase));
        return nodes;
    }

    /// <summary>实例 ID 最后一段：纯设备序列号（不含 &amp;）才算序列号，含 &amp; 的是按端口位置生成的实例 ID（换口就变）。</summary>
    internal static string? SerialFromInstanceId(string instanceId)
    {
        int cut = instanceId.LastIndexOf('\\');
        string last = cut < 0 ? instanceId : instanceId[(cut + 1)..];
        return last.Length == 0 || last.Contains('&') ? null : last;
    }

    internal static XInputBus BusFromInstanceId(string instanceId)
    {
        if (instanceId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) return XInputBus.Usb;
        if (instanceId.StartsWith(@"BTHENUM\", StringComparison.OrdinalIgnoreCase)
            || instanceId.StartsWith(@"BTHLE\", StringComparison.OrdinalIgnoreCase)) return XInputBus.Bluetooth;
        return XInputBus.Unknown;
    }

    /// <summary>读字符串属性（UTF-16；STRING_LIST 取第一项）；不存在时返回 null。</summary>
    private static string? ReadString(IntPtr set, ref SP_DEVINFO_DATA did, DevPropKey key)
    {
        SetupDiGetDevicePropertyW(set, ref did, ref key, out _, null, 0, out uint required, 0);
        if (required == 0) return null;
        var buf = new byte[required];
        if (!SetupDiGetDevicePropertyW(set, ref did, ref key, out uint type, buf, required, out _, 0)) return null;
        if (type != DEVPROP_TYPE_STRING && type != DEVPROP_TYPE_STRING_LIST) return null;
        string text = Encoding.Unicode.GetString(buf).TrimEnd('\0');
        return text.Length == 0 ? null : text;
    }
}
