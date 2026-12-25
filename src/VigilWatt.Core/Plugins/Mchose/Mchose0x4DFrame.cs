using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 0x4D 族共用帧编解码——构造、定位、设备信息/身份解析与连接枚举。
/// 2026/12/13 12:00:00 20211
/// 鼠标专用 DPI/性能/状态事件留在 Mchose0x4DCodec；KeyboardV3 只复用这里。
/// </summary>
public static class Mchose0x4DFrame
{
    private const int DeviceInfoPayloadLength = 14;
    private const int IdentityPayloadLength = 4;
    private static readonly int[] Offsets = [0, 1];

    /// <summary>构造一帧；0x4D 鼠标 flags=1 与 keyboard-v3 的 flags=3 都写 XOR 校验。</summary>
    public static byte[] Build(byte reportId, byte version, ushort command, byte flags, byte sequence,
        params byte[] payload)
    {
        var frame = new byte[Mchose0x4DCodec.FrameLength];
        frame[0] = reportId;
        frame[1] = version;
        frame[2] = flags;
        frame[3] = (byte)payload.Length;
        frame[4] = (byte)(command & 0xFF);
        frame[5] = (byte)(command >> 8);
        frame[6] = 0;
        frame[7] = sequence;
        Array.Copy(payload, 0, frame, 8, payload.Length);

        if (flags is 1 or 3)
        {
            byte xor = 0;
            for (int i = 2; i < 8 + payload.Length; i++) xor ^= frame[i];
            frame[8 + payload.Length] = xor;
        }
        return frame;
    }

    public static bool LooksLikeReply(byte[] input)
        => TryLocate(input, Mchose0x4DCodec.ReportId, Mchose0x4DCodec.Version, null, out _, out _);

    public static bool TryParseDeviceInfo(byte[] frame, out int percent, out byte chargeStatus,
        out byte connectStatus)
    {
        percent = 0;
        chargeStatus = 0;
        connectStatus = 0;

        if (!TryLocate(frame, Mchose0x4DCodec.ReportId, Mchose0x4DCodec.Version,
                Mchose0x4DCodec.CmdDeviceInfo, out int p, out int len)) return false;
        if (len < DeviceInfoPayloadLength) return false;

        int value = frame[p + 12];
        if (!IsPlausiblePercent(value)) return false;

        connectStatus = frame[p + 10];
        chargeStatus = frame[p + 11];
        percent = value;
        return true;
    }

    public static bool TryParseDeviceIdentity(byte[] frame, out ushort vendorId, out ushort productId)
    {
        vendorId = 0;
        productId = 0;

        if (!TryLocate(frame, Mchose0x4DCodec.ReportId, Mchose0x4DCodec.Version,
                Mchose0x4DCodec.CmdDeviceInfo, out int p, out int len)) return false;
        if (len < IdentityPayloadLength) return false;

        vendorId = (ushort)(frame[p] | frame[p + 1] << 8);
        productId = (ushort)(frame[p + 2] | frame[p + 3] << 8);
        return true;
    }

    public static ConnectionKind ToConnectionKind(byte connectStatus) => connectStatus switch
    {
        1 => ConnectionKind.Wired,
        2 => ConnectionKind.Wireless24G,
        _ => ConnectionKind.Unknown,
    };

    /// <summary>不校验校验字节：0x4D 应答的校验位可能为 0，官方也从不校验。</summary>
    internal static bool TryLocate(byte[] frame, byte reportId, byte version, ushort? command,
        out int payloadOffset, out int payloadLength)
    {
        payloadOffset = 0;
        payloadLength = 0;

        foreach (int off in Offsets)
        {
            if (frame.Length < off + 8) continue;
            if (frame[off] != reportId || frame[off + 1] != version) continue;

            int declared = frame[off + 3];
            if (frame.Length < off + 8 + declared) continue;
            if (command.HasValue && (frame[off + 4] | (frame[off + 5] << 8)) != command.Value) continue;

            payloadOffset = off + 8;
            payloadLength = declared;
            return true;
        }
        return false;
    }

    internal static bool IsPlausiblePercent(int percent) => percent is >= 1 and <= 100;
}
