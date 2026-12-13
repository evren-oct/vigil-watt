using System.Buffers.Binary;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 K7 Ultra 的官方 Feature `0x11/0x06` 电量读取（反码响应）。
/// 2026/12/03 12:00:00 20211
/// 帧、偏移、码表与窗口来自 specs/mchose-k7-ultra.protocols.json，见 docs/hardware/brands/mchose.md §7。
/// </summary>
internal static class MchoseK7UltraCodec
{
    public static string ProtocolName => Spec.ProtocolName;
    public static byte ReportId => Spec.ReportId;
    public static int PayloadLength => Spec.QueryPayload.Length;
    public static int ResponseLength => Spec.ResponseLength;
    internal static MchoseK7UltraSpec Spec => MchoseK7UltraSpec.Instance;

    /// <summary>官方 newMouseFilters 只登记 0xFF01 / 0xFF0B 两页；身份来自运行目录。</summary>
    public static bool IsSupportedInterface(ushort vendorId, ushort productId,
        ushort usagePage, ushort featureLength, string? product = null)
    {
        if (!MchoseDeviceCatalog.TryGet(vendorId, productId, out var entry)
            || !string.Equals(entry.Protocol, ProtocolName, StringComparison.Ordinal))
            return false;
        if (!string.IsNullOrWhiteSpace(entry.ProductContains)
            && (string.IsNullOrWhiteSpace(product)
                || !product.Contains(entry.ProductContains, StringComparison.OrdinalIgnoreCase)))
            return false;
        return Spec.InterfacePages.Contains((int)usagePage)
               && featureLength >= Spec.MinFeatureLength;
    }

    /// <summary>官方 mouseDeviceReadOrder = `11 06 00×19`，数据段逐字节取反。</summary>
    public static byte[] BuildBatteryQueryPayload() => Spec.QueryPayload.ToArray();

    /// <summary>官方 inputreport 先到 raw `1A F9`；Windows 缓冲可能多一个 report ID。</summary>
    public static bool IsBatteryNotification(ReadOnlySpan<byte> frame)
    {
        var notification = Spec.Notification;
        if (notification.Prefix.Length == 0 || frame.Length < notification.Prefix.Length)
            return false;
        if (notification.ReportId is { } reportId && frame[0] == reportId)
            return frame[1..].StartsWith(notification.Prefix);
        return notification.AllowMissingReportId && frame.StartsWith(notification.Prefix);
    }

    /// <summary>解析 GetFeature 的 `11 F9` 反码回包，字段顺序照官方 mouseDeviceReadParser。</summary>
    /// <returns>帧头或电量越界返回 false；pid==0 / battery==0 返回未连接状态。</returns>
    public static bool TryParse(ReadOnlySpan<byte> frame, out MchoseK7UltraReading reading)
    {
        reading = default;
        var spec = Spec;
        if (frame.Length < spec.PayloadOffset + spec.PayloadLength) return false;
        if (frame[0] != spec.ReportId || frame[1] != spec.QueryPayload[0]) return false;

        var payload = new byte[spec.PayloadLength];
        for (int i = 0; i < payload.Length; i++)
            payload[i] = (byte)(frame[spec.PayloadOffset + i] ^ spec.PayloadXor);

        int vid = ReadField(payload, spec.Fields.Vid!);
        int pid = ReadField(payload, spec.Fields.Pid!);
        uint firmware = (uint)ReadField(payload, spec.Fields.Firmware!);
        int flags = ReadField(payload, spec.Fields.ConnectStatus!);
        int percent = ReadField(payload, spec.Fields.Battery!);
        int chargeStatus = ReadField(payload, spec.Fields.Charge!);
        bool connectStatus = (flags >> spec.Fields.ConnectStatus!.Bit & 1) != 0;

        // 官方 readState：pid==0 或 batteryLevel<=0 即 breakConnect；其余字段不再参与判定。
        if (pid == 0 || percent < spec.MinBattery)
        {
            reading = new MchoseK7UltraReading(
                0, ChargingState.Unknown, ConnectionKind.Unknown,
                (ushort)vid, (ushort)pid, firmware, connectStatus, Connected: false);
            return true;
        }

        if (percent > spec.MaxBattery) return false;

        reading = new MchoseK7UltraReading(
            percent,
            ResolveCharging(chargeStatus, percent, spec),
            ResolveConnection(flags, spec),
            (ushort)vid,
            (ushort)pid,
            firmware,
            connectStatus,
            Connected: true);
        return true;
    }

    private static int ReadField(ReadOnlySpan<byte> payload, MchoseK7UltraSpec.K7Field field)
    {
        if (field.Offset < 0 || field.Offset >= payload.Length) return 0;
        int value = field.Type switch
        {
            "u16" when field.Offset + 2 <= payload.Length
                => BinaryPrimitives.ReadUInt16LittleEndian(payload[field.Offset..]),
            "u32" when field.Offset + 4 <= payload.Length
                => (int)BinaryPrimitives.ReadUInt32LittleEndian(payload[field.Offset..]),
            _ => payload[field.Offset],
        };
        return field.Type is "u16" or "u32" ? value : value & field.Mask;
    }

    private static ChargingState ResolveCharging(
        int chargeStatus, int percent, MchoseK7UltraSpec spec)
    {
        if (spec.Fields.Charge?.Map is not { } map
            || !map.TryGetValue(chargeStatus, out var text))
            return ChargingState.Unknown;
        return text switch
        {
            "charging" => ChargingState.Charging,
            "full" => ChargingState.Full,
            "discharging" => percent >= spec.FullAt
                ? ChargingState.Full
                : ChargingState.Discharging,
            _ => ChargingState.Unknown,
        };
    }

    private static ConnectionKind ResolveConnection(int flags, MchoseK7UltraSpec spec)
    {
        var mode = spec.Fields.ConnectMode;
        if (mode?.Map is not { } map || !map.TryGetValue(flags & mode.Mask, out var text))
            return ConnectionKind.Unknown;
        return text switch
        {
            "wired" => ConnectionKind.Wired,
            "wireless2g" => ConnectionKind.Wireless24G,
            _ => ConnectionKind.Unknown,
        };
    }
}

/// <summary>K7 Ultra 一条应答的字段；Connected=false 表示官方 breakConnect，Connection 为 connectMode 映射。</summary>
internal readonly record struct MchoseK7UltraReading(
    int Percent,
    ChargingState Charging,
    ConnectionKind Connection,
    ushort Vid,
    ushort Pid,
    uint FirmwareVersion,
    bool ConnectStatus,
    bool Connected);
