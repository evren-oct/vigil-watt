using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 A5 V2 Ultra 的反码 Feature 电量协议；VID/PID/reportId 来自 JSON。
/// 2026/10/19 20:38:41 kaniu
/// 帧结构、命令与真机样本见 docs/hardware/brands/mchose.md §6。
/// </summary>
internal static class MchoseA5Codec
{
    private static MchoseA5Spec Spec => MchoseA5Spec.Instance;

    public static ushort VendorId => Spec.VendorId;
    public static ushort ProductId => Spec.ProductId;
    public static byte ReportId => Spec.ReportId;
    public static int PayloadLength => Spec.PayloadLength;

    public static byte[] BuildBatteryQueryPayload()
    {
        var payload = new byte[PayloadLength];
        Array.Fill(payload, (byte)0xFF);
        payload[0] = Spec.QueryFirstByte;
        return payload;
    }

    public static bool IsBatteryNotification(ReadOnlySpan<byte> frame)
        => frame.Length >= 3
           && frame[0] == Spec.NotificationReportId
           && frame[2] == Spec.NotificationPrefix[0];

    public static bool TryParse(ReadOnlySpan<byte> frame, out int percent, out ChargingState charging)
    {
        percent = 0;
        charging = ChargingState.Unknown;
        if (frame.Length < PayloadLength + 1 || frame[0] != ReportId || frame[1] != Spec.QueryFirstByte)
            return false;
        int vid = (frame[2] ^ 0xFF) | ((frame[3] ^ 0xFF) << 8);
        int pid = (frame[4] ^ 0xFF) | ((frame[5] ^ 0xFF) << 8);
        if (!Spec.BodyVendorIds.Contains((ushort)vid) || !Spec.BodyProductIds.Contains((ushort)pid))
            return false;
        int level = frame[11] ^ 0xFF;
        int charge = frame[12] ^ 0xFF;
        if (level > 100 || charge > 2) return false;
        percent = level;
        charging = charge switch
        {
            0 => ChargingState.Discharging,
            1 => ChargingState.Charging,
            2 => ChargingState.Full,
            _ => ChargingState.Unknown,
        };
        return true;
    }
}
