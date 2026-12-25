namespace VigilWatt.Core.Plugins.Atk;

using VigilWatt.Core.Models;

/// <summary>
/// 功 能： ATK 新固件 FF05 通道的 64 字节寄存器读（接收器与有线本体），与 FF02 的 17 字节 op 帧无共用字段。
/// 2026/11/01 17:05 xliu
/// 帧样本来自社区实测（2026-10-31），本机无该设备、未复测；帧格式与判据见 docs/hardware/brands/atk.md 的 FF05 一节。
/// </summary>
internal static class AtkFf05Codec
{
    /// <summary>该接口唯一的 output report ID。</summary>
    public const byte ReportId = 0x08;

    /// <summary>线上帧长度（含 report ID）；in / out 都是 64。</summary>
    public const int ReportLength = 64;

    /// <summary>响应固定标记；普通鼠标报文凑不出后面的寄存器回显。</summary>
    private const byte ReplyMark = 0x72;

    /// <summary>电量寄存器 0x0107（小端），请求与响应都以它定位。</summary>
    private const byte RegisterLow = 0x07;
    private const byte RegisterHigh = 0x01;

    /// <summary>相对 0x72 标记的偏移：电量 1 字节、电压 2 字节。</summary>
    private const int PercentOffset = 6;
    private const int MillivoltOffset = 7;

    // 仅允许读取电量寄存器。用既有无线帧或将其路由清零后的有线帧校验目录。
    internal static bool ValidRequest(string request, byte report)
    {
        var frame = Convert.FromHexString(request);
        return report == ReportId && frame.Length == 8 && frame[0] == ReportId &&
            frame[1] == 0x7D && frame[2] == ReplyMark && frame[4] == 0x00 &&
            ((frame[3], frame[5]) is (0x02, 0x01) or (0, 0)) &&
            frame[6] == RegisterLow && frame[7] == RegisterHigh;
    }

    internal static byte[] BuildQuery(string request)
    {
        if (!ValidRequest(request, ReportId)) throw new InvalidDataException("Invalid battery request");
        var frame = new byte[ReportLength];
        Convert.FromHexString(request).CopyTo(frame, 0);
        return frame;
    }

    /// <summary>
    /// 解析电量响应；null = 不是本协议报文，或电量是休眠/关机占位。
    /// 判定靠"标记 + 寄存器回显"两项对上，比单看字节范围可靠。
    /// </summary>
    public static (int Percent, int Millivolts, ChargingState Charging)? TryParse(byte[]? input)
    {
        if (!TryLocate(input, out var frame)) return null;

        int percent = frame[PercentOffset];
        if (percent is < 2 or > 100) return null;      // 0 / 1 是休眠、关机占位

        // ⚠ 小端，与 AtkCodec 的大端相反：C1 0E = 3777 mV。别顺手把两边统一。
        int millivolts = frame[MillivoltOffset] | (frame[MillivoltOffset + 1] << 8);

        // 本寄存器没有充电位，每个周期只发一条查询。
        return (percent, millivolts, ChargingState.Unknown);
    }

    private static bool TryLocate(byte[]? input, out ReadOnlySpan<byte> frame)
    {
        frame = default;
        if (input == null) return false;
        if (input.Length == ReportLength && input[0] == ReportId) frame = input.AsSpan(1);
        else if (input.Length == ReportLength - 1) frame = input;
        else return false;
        return frame[0] == ReplyMark && frame[1] == 0 && frame[3] == 0 &&
            frame[4] == RegisterLow && frame[5] == RegisterHigh;
    }
}
