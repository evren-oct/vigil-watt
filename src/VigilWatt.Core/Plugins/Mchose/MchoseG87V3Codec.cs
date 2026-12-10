using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 G87 V3 键盘（`3837:1015`，FF80 通道）的 0x4D 帧构造与设备信息解析。
/// 2026/11/27 23:10:00 Leejangho
/// 帧与字段取自 M HUB 前端 WebHID 实测流量，见 docs/hardware/brands/mchose.md G87 V3 一节。
/// </summary>
public static class MchoseG87V3Codec
{
    public const ushort VendorId = 0x3837;
    public const ushort ProductId = 0x1015;
    public const ushort UsagePage = 0xFF80;
    public const ushort Usage = 0x0001;

    public const byte ReportId = 0x4D;
    public const byte Version = 0x01;

    /// <summary>G87 V3 用 0x03（不是 K7 那代的 0x01）；校验位两种都是 XOR([2 .. 7+len])。</summary>
    public const byte Flags = 0x03;

    public const int FrameLength = 64;
    public const ushort CmdDeviceInfo = 0x0900;

    /// <summary>设备信息应答的载荷里：连接状态 / 充电位 / 电量 / 游戏模式。</summary>
    private const int PayloadLength = 14;
    private const int OffsetConnect = 10;
    private const int OffsetCharge = 11;
    private const int OffsetBattery = 12;
    private const int OffsetGameMode = 13;

    /// <summary>
    /// 认领判据是完整指纹：同 VID 下还有 FF81(0x4E)、FF70(无 ID) 与 20 字节键盘会话通道，
    /// 只要接口不对就会把帧发给别的设备。
    /// </summary>
    public static bool IsSupportedInterface(ushort vendorId, ushort productId,
        ushort usagePage, ushort usage, ushort inputLength, ushort outputLength)
        => vendorId == VendorId
           && productId == ProductId
           && usagePage == UsagePage
           && usage == Usage
           && inputLength == FrameLength
           && outputLength == FrameLength;

    /// <summary>读设备信息（含电量）。seq 由调用方递增，设备会原样回显。</summary>
    public static byte[] BuildDeviceInfoQuery(byte seq) => BuildFrame(CmdDeviceInfo, seq);

    public static byte[] BuildFrame(ushort command, byte seq, params byte[] payload)
    {
        var frame = new byte[FrameLength];
        frame[0] = ReportId;
        frame[1] = Version;
        frame[2] = Flags;
        frame[3] = (byte)payload.Length;
        frame[4] = (byte)(command & 0xFF);
        frame[5] = (byte)(command >> 8);
        frame[6] = 0x00;
        frame[7] = seq;
        Array.Copy(payload, 0, frame, 8, payload.Length);

        byte xor = 0;
        for (int i = 2; i < 8 + payload.Length; i++) xor ^= frame[i];
        frame[8 + payload.Length] = xor;
        return frame;
    }

    /// <summary>
    /// 解析 `0x0900` 应答。设备休眠或未连上时只回很短的帧，长度不足一律当无读数。
    /// 充电位：3 = 充电中、4 = 已充满、0/2 = 放电；其余按未知处理。
    /// </summary>
    public static bool TryParseDeviceInfo(byte[] frame, out int percent, out ChargingState charging,
        out int connectStatus)
    {
        percent = 0;
        charging = ChargingState.Unknown;
        connectStatus = 0;

        foreach (int off in new[] { 0, 1 })
        {
            if (frame.Length < off + 8 + PayloadLength) continue;
            if (frame[off] != ReportId || frame[off + 1] != Version) continue;
            if (frame[off + 4] != (CmdDeviceInfo & 0xFF) || frame[off + 5] != (CmdDeviceInfo >> 8)) continue;

            int battery = frame[off + 8 + OffsetBattery];
            if (battery is <= 0 or > 100) return false;

            percent = battery;
            connectStatus = frame[off + 8 + OffsetConnect];
            charging = frame[off + 8 + OffsetCharge] switch
            {
                3 => ChargingState.Charging,
                4 => ChargingState.Full,
                0 or 2 => ChargingState.Discharging,
                _ => ChargingState.Unknown,
            };
            return true;
        }
        return false;
    }

    /// <summary>这一帧是不是设备在说话（只要有 0x4D 帧头且长度合理就算，用于"已应答"记账）。</summary>
    public static bool LooksLikeReply(byte[] frame)
        => frame.Length >= 8 && (frame[0] == ReportId || (frame.Length >= 9 && frame[1] == ReportId));
}
