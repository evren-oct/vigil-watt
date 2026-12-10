using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Asus;

/// <summary>
/// 功 能： 接口到链路的推断——耳机那条 0B05:1AFA 是 2.4G 接收器的 HID 通道，记 Inferred Wireless24G。
/// 2026/12/11 04:20:00 Leejangho
/// 有线形态不会走这颗 dongle（本机另一条华硕耳机 HID 是 0B05:1B5F，USB 自述 Airoha Headset Gaming），
/// 键盘通道未核实所以留空；证据与未测项见 docs/hardware/brands/asus-rog.md §5。
/// </summary>
internal static class AsusConnectionPolicy
{
    /// <summary>只认已核实的接收器接口指纹：指纹本身含 PID，少滤会碰别家硬件（见 AsusHeadsetCodec）。</summary>
    public static TelemetryValue<ConnectionKind> For(HidDeviceInfo info, DateTimeOffset observedAt)
        => AsusHeadsetCodec.IsHeadsetInterface(info)
            ? TelemetryValue<ConnectionKind>.Inferred(ConnectionKind.Wireless24G, observedAt)
            : TelemetryValue<ConnectionKind>.Unknown;
}
