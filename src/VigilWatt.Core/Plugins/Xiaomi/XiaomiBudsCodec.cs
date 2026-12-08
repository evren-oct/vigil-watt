using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Xiaomi;

/// <summary>
/// 一次 GET_DEVICE_INFO / REPORT_STATUS 解出的三路电量。
/// 耳机本体与充电仓各报各的，仓在耳机取出时固定报 0xFF（未知）。
/// </summary>
internal readonly record struct BudsBattery(
    int? Left, int? Right, int? Case,
    bool LeftCharging, bool RightCharging, bool CaseCharging)
{
    /// <summary>两只耳机里较低的那只——托盘要的是"还能撑多久"，取高值会漏掉快没电的那只。</summary>
    public static int? LowerOf(int? a, int? b)
    {
        if (a is null) return b;
        if (b is null) return a;
        return Math.Min(a.Value, b.Value);
    }

    /// <summary>设备面显示的百分比；耳机都读不到时才退回充电仓的值。</summary>
    public int? Percent => LowerOf(Left, Right) ?? Case;

    /// <summary>充电状态按"被采信的那一路"判定，不能拿仓的状态去描述耳机。</summary>
    public ChargingState Charging
    {
        get
        {
            if (Percent is not { } percent) return ChargingState.Unknown;

            int? ear = LowerOf(Left, Right);
            bool charging = ear.HasValue
                ? (Left == ear && LeftCharging) || (Right == ear && RightCharging)
                : CaseCharging;
            return ChargingStateMap.FromChargingFlag(charging, percent);
        }
    }
}

/// <summary>
/// 功 能： 小米/Redmi 耳机应答的 TLV 解析（[len][id][value…]，len 含 id 与 value），纯逻辑。
/// 2026/12/08 18:33:12 home
/// 电量在 GET_DEVICE_INFO 的 id 07 里；同一 id 在不同 opcode 下含义不同，混用会把设备名当电量。
/// </summary>
internal static class XiaomiBudsCodec
{
    /// <summary>GET_DEVICE_INFO 应答里的电量字段。</summary>
    public const byte TlvBatteryInDeviceInfo = 0x07;

    /// <summary>REPORT_STATUS 推送里承载电量的字段（id 含义随 opcode 变化，故单列常量）。</summary>
    public const byte TlvBatteryInReportStatus = 0x00;

    /// <summary>GET_DEVICE_RUN_INFO 应答里承载当前降噪模式的字段。</summary>
    public const byte TlvNoiseModeInRunInfo = 0x09;

    /// <summary>NOTIFY_CONFIG 里"降噪模式已变"的条目标记。</summary>
    public const byte NotifyNoiseMarker = 0x0B;

    /// <summary>电量字节的"未知"哨兵：耳机取出时充电仓固定报这个。</summary>
    public const byte UnknownPercent = 0xFF;

    /// <summary>拆 TLV；遇到长度不自洽就停下（后面的字节不可信，继续猜会读出假电量）。</summary>
    public static List<(byte Id, byte[] Value)> ParseTlv(ReadOnlySpan<byte> payload)
    {
        var items = new List<(byte Id, byte[] Value)>();
        int i = 0;
        while (i + 2 <= payload.Length)
        {
            int length = payload[i];
            if (length < 1 || i + 1 + length > payload.Length) break;
            items.Add((payload[i + 1], payload.Slice(i + 2, length - 1).ToArray()));
            i += 1 + length;
        }
        return items;
    }

    /// <summary>
    /// 从一帧里取电量。只认本协议里确实承载电量的两个位置，其余 opcode 一律不猜。
    /// 返回 false = 这帧没有电量信息（不是错误）。
    /// </summary>
    public static bool TryReadBattery(BudsFrame frame, out BudsBattery battery)
    {
        battery = default;
        if (frame.IsRequest) return false;

        byte fieldId = frame.Opcode switch
        {
            XiaomiBudsFrame.OpGetDeviceInfo => TlvBatteryInDeviceInfo,
            XiaomiBudsFrame.OpReportStatus => TlvBatteryInReportStatus,
            _ => 0,
        };
        if (frame.Opcode != XiaomiBudsFrame.OpGetDeviceInfo &&
            frame.Opcode != XiaomiBudsFrame.OpReportStatus) return false;

        foreach (var (id, value) in ParseTlv(frame.Payload))
        {
            if (id != fieldId) continue;
            if (!LooksLikeBatteryTriplet(value)) continue;

            battery = new BudsBattery(
                DecodePercent(value[0], out bool leftCharging),
                DecodePercent(value[1], out bool rightCharging),
                DecodePercent(value[2], out bool caseCharging),
                leftCharging, rightCharging, caseCharging);
            return true;
        }
        return false;
    }

    /// <summary>
    /// 从 GET_DEVICE_RUN_INFO 应答里取当前降噪模式（0 关闭 / 1 降噪 / 2 通透）。
    /// 模式是设备的实时状态，只能在同一会话里问，不能缓存了事。
    /// </summary>
    public static bool TryReadNoiseMode(BudsFrame frame, out byte mode)
    {
        mode = 0;
        if (frame.IsRequest || frame.Opcode != XiaomiBudsFrame.OpGetDeviceRunInfo) return false;

        foreach (var (id, value) in ParseTlv(frame.Payload))
        {
            if (id != TlvNoiseModeInRunInfo || value.Length < 1) continue;
            mode = value[0];
            return true;
        }
        return false;
    }

    /// <summary>从 NOTIFY_CONFIG 推送里取模式变化，条目形如 <c>[0b][mode][strength]</c>。</summary>
    public static bool TryReadNoiseNotify(BudsFrame frame, out byte mode)
    {
        mode = 0;
        if (frame.Opcode != XiaomiBudsFrame.OpNotifyConfig) return false;

        foreach (var (id, value) in ParseTlv(frame.Payload))
        {
            if (id != 0x00 || value.Length < 3 || value[0] != NotifyNoiseMarker) continue;
            mode = value[1];
            return true;
        }
        return false;
    }

    /// <summary>
    /// 三字节是否像电量：每字节要么是 0xFF，要么低 7 位 ≤ 100。
    /// REPORT_STATUS 的 id 00 在别的 opcode 下是**设备名文本**，这道校验用来挡住把 "Red…" 当电量。
    /// </summary>
    private static bool LooksLikeBatteryTriplet(byte[] value)
    {
        if (value.Length != 3) return false;
        foreach (var b in value)
            if (b != UnknownPercent && (b & 0x7F) > 100) return false;
        return true;
    }

    /// <summary>位 7 是充电标志，低 7 位是百分比；0xFF = 未知。</summary>
    private static int? DecodePercent(byte raw, out bool charging)
    {
        charging = (raw & 0x80) != 0;
        if (raw == UnknownPercent) return null;
        return raw & 0x7F;
    }
}
