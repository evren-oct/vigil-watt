using System.Text;

namespace VigilWatt.Core.Plugins.TurtleBeach;

/// <summary>
/// 功 能： 乌龟海岸 RACE-over-HID 协议的纯帧逻辑：SGSI 查询构造、报告碎片提取与电量解析。
/// 2026/10/25 03:30:00 xliu
/// 帧布局与键位（0x240=电量、0x250=充电）真机实测 + 开源项目 Neap（lykosapps/Neap）交叉验证，
/// 见 docs/hardware/brands/turtlebeach.md。不碰句柄、不写日志，便于单测。
/// </summary>
public static class TurtleBeachCodec
{
    public const ushort VendorId = 0x10F5;
    /// <summary>Stealth 600X Gen 3（即 Stealth 600 MAX）的 2.4G 接收器。其它 Stealth Gen 3 型号未验证，不放宽。</summary>
    public const ushort Stealth600Gen3Pid = 0x2275;
    public const ushort VendorUsagePage = 0xFF13;
    public const ushort VendorUsage = 0x0001;
    public const int HidReportLength = 62;
    public const byte OutReportId = 0x06;
    public const byte InReportId = 0x07;

    public static bool IsSupportedInterface(ushort vendorId, ushort productId,
        ushort usagePage, ushort usage, ushort inputLength, ushort outputLength, byte? reportId)
        => vendorId == VendorId && productId == Stealth600Gen3Pid
           && usagePage == VendorUsagePage && usage == VendorUsage
           && inputLength == HidReportLength && outputLength == HidReportLength
           && reportId == OutReportId;

    /// <summary>
    /// 构造 SGSI（读 general state 0x2xx，含电量 0x240）查询帧，62 字节。
    /// RACE 封装：<c>06 总长LE 05 5A inner长LE</c> + <c>02 99 48 01 FB 计数器BE 00×7 61 00 "SGSI"</c>。
    /// <paramref name="counter"/> 从 1 起递增——**真机实测 0 会被静默丢弃**（Neap 的 NextCounter 同款约定）。
    /// </summary>
    public static byte[] BuildSgsi(ushort counter)
    {
        var frame = new byte[HidReportLength];
        frame[0] = OutReportId;
        frame[1] = 0x18;      // 总长 LE = 24（05 5A ll ll + inner 20）
        frame[3] = 0x05;      // RACE start
        frame[4] = 0x5A;      // 命令（应答为 0x5B）
        frame[5] = 0x14;      // inner 长 LE = 20
        frame[7] = 0x02;      // RACE 命令号 0x9902 (LE)
        frame[8] = 0x99;
        frame[9] = 0x48;
        frame[10] = 0x01;     // 无参数动词
        frame[11] = 0xFB;     // 消息计数器（大端）
        frame[CounterOffset] = (byte)(counter >> 8);
        frame[CounterOffset + 1] = (byte)(counter & 0xFF);
        frame[21] = 0x61;     // 读 tag
        frame[22] = 0x00;
        frame[23] = (byte)'S';
        frame[24] = (byte)'G';
        frame[25] = (byte)'S';
        frame[26] = (byte)'I';
        return frame;
    }

    /// <summary>
    /// 是否为本协议的 SGSI 查询帧（计数器任意）：供句柄授权策略判断"这一帧允许发出去"。
    /// 以 <see cref="BuildSgsi"/> 为唯一真相——按帧内计数器重建一份逐字节比对，不在别处复制协议常量。
    /// </summary>
    public static bool IsSgsiQuery(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != HidReportLength || frame[0] != OutReportId) return false;
        ushort counter = (ushort)((frame[CounterOffset] << 8) | frame[CounterOffset + 1]);
        return frame.SequenceEqual(BuildSgsi(counter));
    }

    private const int CounterOffset = 12;

    /// <summary>
    /// 从一份 62 字节 input 报告里取出有效载荷：剥掉 report ID 后，
    /// [1..2]（原帧位置）非 0 且 ≤ 可用字节数时是本报告的有效长度（真机实测 0x0E/0x3B 两种），
    /// 0 表示整段都是（完整 RACE 帧的报告如此）。
    /// </summary>
    public static ReadOnlySpan<byte> PayloadOf(byte[] report)
    {
        if (report.Length < 4 || report[0] != InReportId) return ReadOnlySpan<byte>.Empty;
        int valid = report[1] | (report[2] << 8);
        int avail = report.Length - 3;
        return valid > 0 && valid <= avail ? report.AsSpan(3, valid) : report.AsSpan(3);
    }

    /// <summary>
    /// 从累积的应答字节流里解析电量与充电标志：找 <c>"240":"&lt;digits&gt;"</c> 与 <c>"250":"&lt;0|1&gt;"</c>。
    /// 前导引号锚定键名（"1240" 不会误配）；多次出现取**最后一次**（最新读数）。
    /// 电量缺失或越界（0 / &gt;100）返回 false——休眠/异常态与真 0% 无法区分，一律不采信。
    /// </summary>
    public static bool TryParseBattery(byte[] accumulated, out int percent, out bool charging)
    {
        percent = 0;
        charging = false;
        string text = Encoding.ASCII.GetString(accumulated);
        if (!TryFindStringKey(text, "240", out string? pctRaw) || pctRaw is not { Length: > 0 }) return false;
        if (!int.TryParse(pctRaw, out percent) || percent is 0 or > 100) return false;
        if (TryFindStringKey(text, "250", out string? chargeRaw))
            charging = chargeRaw == "1";
        return true;
    }

    /// <summary>在 JSON 文本流里找 <c>"key":"value"</c>（值内到下一个引号为止），取最后一次出现。</summary>
    private static bool TryFindStringKey(string text, string key, out string? value)
    {
        value = null;
        string needle = $"\"{key}\":\"";
        int at = text.LastIndexOf(needle, StringComparison.Ordinal);
        if (at < 0) return false;
        at += needle.Length;
        int end = text.IndexOf('"', at);
        if (end < 0) return false;
        value = text[at..end];
        return true;
    }
}
