using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Hid;

namespace VigilWatt.Core.Plugins.Flydigi;

/// <summary>
/// 功 能： 飞智 NewXInput 心跳帧的构造与解析（APEX5 / APEX6）。
/// 2026/10/22 21:50:00 xliu
/// 字节表、证据链与未验证项见 docs/hardware/brands/flydigi.md。
/// </summary>
public static class FlydigiCodec
{
    public const ushort VendorId = 0x37D7;
    public const ushort Apex5DonglePid = 0x2501;

    /// <summary>厂商协议集合；同一 dongle 上另有一个 0xFFEE 集合不承载电量。</summary>
    public const ushort VendorUsagePage = 0xFFA0;
    public const ushort VendorUsage = 0x0001;

    /// <summary>含 report ID 的整帧长度。</summary>
    public const int HidReportLength = 32;

    /// <summary>caps 读不到输出 report ID 时的兜底值（实测接口就是 0x03）。</summary>
    public const byte FallbackWriteReportId = 0x03;

    public const byte Prefix0 = 0x5A;
    public const byte Prefix1 = 0xA5;
    public const byte HeartbeatCmd = 0x01;

    /// <summary>档位上限：0–5 共 6 档，×20 = 百分比。</summary>
    public const byte MaxLevel = 5;

    /// <summary>插线后状态字节整体变成 0x11，此时**不含电量**（见文档 §4）。</summary>
    public const byte ChargingCode = 0x11;

    /// <summary>状态字节相对帧头 0x5A 的偏移（整帧绝对下标 12）。</summary>
    private const int StatusOffset = 11;

    /// <summary>一条心跳应答的解析结果；<paramref name="Percent"/> 为 null 表示"充电中，电量未知"。</summary>
    public readonly record struct Status(int? Percent, byte RawLevel, bool IsCharging);

    /// <summary>构造心跳请求。<paramref name="reportId"/> 取 caps 的值，长度取输出报文长度。</summary>
    public static byte[] CreateHeartbeat(byte reportId, int length)
    {
        var frame = new byte[Math.Max(length, HidReportLength)];
        frame[0] = reportId;
        frame[1] = Prefix0;
        frame[2] = Prefix1;
        frame[3] = HeartbeatCmd;
        frame[4] = 0x02;
        frame[5] = 0x03;
        return frame;
    }

    private sealed record Apex6Route(string Pid, string Product, int Size, byte Report, int ModelOffset,
        byte Apex5Model, byte Model, byte LevelMask, int StateShift, int MaxLevel, byte Charging, byte Full, string Evidence);

    private static readonly Apex6Route Apex6 = LoadApex6();
    internal static readonly ushort Apex6DonglePid = Convert.ToUInt16(Apex6.Pid, 16);

    private static Apex6Route LoadApex6()
    {
        using var stream = typeof(FlydigiCodec).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Flydigi.flydigi-catalog.json") ?? throw new InvalidDataException("Missing Flydigi route");
        var route = JsonSerializer.Deserialize<Apex6Route>(stream, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        }) ?? throw new InvalidDataException("Empty Flydigi route");
        if (route.Size <= HidReportLength || route.ModelOffset < 0 || route.ModelOffset >= StatusOffset ||
            route.MaxLevel is < 1 or > 100 || route.StateShift is < 1 or > 7 ||
            string.IsNullOrWhiteSpace(route.Product) || string.IsNullOrWhiteSpace(route.Evidence))
            throw new InvalidDataException("Invalid Flydigi route");
        return route;
    }

    internal static bool TryParseInput(byte[] input, HidDeviceInfo info, out Status status)
    {
        status = default;
        return Matches(info) && input.Length == info.InputReportLength &&
            TryParse(input, info.ProductId, out status);
    }

    internal static bool Matches(HidDeviceInfo info)
        => IsSupportedInterface(info.VendorId, info.ProductId, info.UsagePage, info.Usage,
            info.InputReportLength, info.OutputReportLength) &&
           (info.ProductId == Apex5DonglePid
               ? info.OutputReportId == null || info.OutputReportId == FallbackWriteReportId
               : info.OutputReportId == Apex6.Report &&
                 Apex6.Product.Equals(info.Product.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsSupportedInterface(ushort vendorId, ushort productId, ushort usagePage, ushort usage,
        ushort inputLength, ushort outputLength)
        => vendorId == VendorId && usagePage == VendorUsagePage && usage == VendorUsage
           && inputLength == outputLength && ((productId == Apex5DonglePid && inputLength == HidReportLength)
               || (productId == Apex6DonglePid && inputLength == Apex6.Size));

    /// <summary>
    /// 解析心跳应答。返回 false = 不是本协议帧（队列里混着摇杆/按键报文与 cmd 0x52 的其它帧）。
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> report, out Status status)
    {
        return TryParse(report, Apex5DonglePid, out status);
    }

    internal static bool TryParse(ReadOnlySpan<byte> report, ushort pid, out Status status)
    {
        status = default;

        // 帧头前可能有 report ID（读 input report 时由驱动前置），只在最前面几个字节里找
        int start = FindPrefix(report);
        if (start < 0 || report.Length < start + StatusOffset + 1) return false;
        if (report[start + 2] != HeartbeatCmd) return false;

        byte level = report[start + StatusOffset];

        if (pid == Apex6DonglePid)
        {
            if (start > 1 || report[start + Apex6.ModelOffset] != Apex6.Model) return false;
            int flags = level >> Apex6.StateShift;
            int bucket = level & Apex6.LevelMask;
            if (bucket > Apex6.MaxLevel || (flags != 0 && flags != Apex6.Charging && flags != Apex6.Full))
                return false;
            int percent = flags == Apex6.Full ? 100 : bucket * 100 / Apex6.MaxLevel;
            status = new Status(percent, level, flags == Apex6.Charging);
            return true;
        }
        if (pid != Apex5DonglePid || start > 1 || report[start + Apex6.ModelOffset] != Apex6.Apex5Model) return false;

        // 充电时设备不再上报档位，而是把这个字节整体换成 0x11。
        // 按档位算会得到 17×20=340%，按低 4 位算会得到 20%（实际是 40%）——两种都错。
        if (level == ChargingCode)
        {
            status = new Status(null, level, true);
            return true;
        }

        // 越界说明不是心跳应答（或协议变了），宁可当没读到也不编一个电量出来
        if (level > MaxLevel) return false;

        status = new Status(level * 20, level, false);
        return true;
    }

    private static int FindPrefix(ReadOnlySpan<byte> report)
    {
        int limit = Math.Min(3, report.Length - 1);
        for (int i = 0; i < limit; i++)
            if (report[i] == Prefix0 && report[i + 1] == Prefix1) return i;
        return -1;
    }
}
