using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Ausdom;

/// <summary>
/// 功 能： 解析 AUSDOM G04 接收器 report 0x0A 的状态帧（64 字节）。
/// 2026/10/31 22:50:34 Zen
/// 帧布局来自真机采集（vigilwatt-capture.zip / 20261128-164752-906F），逐字节对齐见 docs/hardware/brands/ausdom.md §1。
/// 充电态一律 Unknown：短帧 C4 的 byte6 是「活动/唤醒」标志而非充电位（见该文 §1.3）。
/// 充电位的权威字节在主动查询帧 report 0x4A（B5 bit1，需写设备 sendReport(19,[19,74,1,0,…]) 主动查询），
/// 本插件零写入（WritesEnabled=false），故不解析 0x4A、充电态保持 Unknown。
///
/// G04 同系列（官方 AHUB 驱动型号表，vendorId 均 13884 / usagePage 65440(0xFFA0) / usage 2）：
///   G04 Ultra：Dongle 65437(0xFF9D) ← 本机实测 / 有线 65436(0xFF9C)
///   G04 Pro：  Dongle 65435(0xFF9B) / 有线 65434(0xFF9A)
///   G04 AIR：  Dongle 65427(0xFF93) / 有线 65426(0xFF92)
/// 各形态均走 configuration=me（同一套 reportCmd：0x4A 无线电量 / 0x87 有线电量 / 0x0A 状态），
/// 故可安全扩展 PID 白名单；除 0xFF9D 外其余型号缺真机采集。
/// </summary>
internal static class AusdomCodec
{
    /// <summary>AUSDOM vendor ID（官方型号表统一 13884）。</summary>
    public const ushort VendorId = 0x363C;

    /// <summary>G04 Ultra（8K，PAW3950）有线直连。</summary>
    public const ushort G04Ultra = 0xFF9C;

    /// <summary>G04 Ultra（8K，PAW3950）2.4G Dongle —— 本机实测唯一型号。</summary>
    public const ushort G04UltraDongle = 0xFF9D;

    /// <summary>G04 Pro（PAW3950）有线直连。</summary>
    public const ushort G04Pro = 0xFF9A;

    /// <summary>G04 Pro（PAW3950）2.4G Dongle。</summary>
    public const ushort G04ProDongle = 0xFF9B;

    /// <summary>G04 AIR（Nearlink，PAW3395）有线直连。</summary>
    public const ushort G04Air = 0xFF92;

    /// <summary>G04 AIR（Nearlink，PAW3395）2.4G Dongle。</summary>
    public const ushort G04AirDongle = 0xFF93;

    /// <summary>G04 全系 PID 白名单（Ultra / Pro / AIR，Dongle 与有线直连）。</summary>
    public static bool IsG04Pid(ushort pid) =>
        pid == G04UltraDongle || pid == G04Ultra ||
        pid == G04ProDongle || pid == G04Pro ||
        pid == G04AirDongle || pid == G04Air;

    /// <summary>状态 input report 的 report ID。</summary>
    public const byte StatusReportId = 0x0A;

    /// <summary>状态帧的子类型（byte1）。</summary>
    private const byte StatusSubType = 0x12;

    /// <summary>信息帧的子类型（byte1）。空闲时的周期心拍，电量在 byte18。</summary>
    private const byte InfoSubType = 0x13;

    private const byte ModeNormal = 0x05;
    private const byte ModeOff = 0x02;

    /// <summary>长帧里的「电量就位」标志（byte5，仅 B4==0 的长帧有效）。</summary>
    private const byte LongBatteryPresent = 0x02;

    /// <summary>
    /// 解析一帧。返回 null = 不是本协议的电池帧（其余字段无意义）。
    /// 充电态一律 Unknown：短帧 C4 的 byte6 经 20261128 低电量复采证实是「活动/唤醒」标志
    /// （操作设备时 00→01，与插拔电无关；拔电后仍长期为 00），不是充电位。见 ausdom.md §1.3。
    /// </summary>
    public static (int Percent, ChargingState Charging)? TryParse(byte[] input)
    {
        if (input == null || input.Length < 7) return null;
        if (input[0] != StatusReportId) return null;

        // 信息帧（0x13）：空闲周期心拍，电量固定在第 18 字节。
        // 采集里它每隔 ~3-4 秒发一次、内容稳定（MAC@B5-B10，电量@B18=94），是设备睡着时的唯一稳定信号源。
        // 该帧无充电位，保持 Unknown。
        if (input[1] == InfoSubType)
        {
            if (input.Length <= 18) return null;
            int infoPercent = input[18];
            if (infoPercent is < 1 or > 100) return null;
            return (infoPercent, ChargingState.Unknown);
        }

        if (input[1] != StatusSubType) return null;

        byte mode = input[2];
        // 只有正常态（0x05）携带电量；关机/子帧（0x02）等不报电量。
        if (mode != ModeNormal) return null;

        byte b3 = input[3];
        int percent;

        if (b3 == 0xC4)
        {
            // 短帧 C4：byte4=电量。byte6 是活动/唤醒标志，不是充电位（见 §1.3），忽略。
            percent = input[4];
        }
        else if (b3 == 0xC7)
        {
            // 短帧 C7：byte4 直接是百分比，未观察到可靠充电位。
            percent = input[4];
        }
        // 长帧（C6）：byte4==0 且 byte5==0x02 时，电量在 byte6；未观察到充电位。
        else if (b3 == 0xC6 && input[4] == 0 && input[5] == LongBatteryPresent)
        {
            percent = input[6];
        }
        else
        {
            return null;
        }

        // 过滤休眠瞬态 / 越界值（基类异常过滤器会再挡一次 94→1 的跳变，这里先剔除明显非电池帧）。
        if (percent is < 1 or > 100) return null;

        return (percent, ChargingState.Unknown);
    }
}
