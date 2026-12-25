using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Aula;

/// <summary>
/// 功 能： 解析狼蛛 G9 耳机 AB 47 4D 0x86 状态帧里的电量及连接状态。
/// 2026/10/19 23:50:00 contributor
/// 帧布局与固件前置条件见 docs/hardware/brands/aula.md §3。
/// </summary>
internal static class AulaG9Codec
{
    /// <summary>该通道的 report ID。</summary>
    public const byte ReportId = 0xAB;

    public static bool TryParse(byte[] input, out int? percent, out ChargingState charging)
        => TryParse(input, out percent, out charging, out _);

    internal static bool TryParse(byte[] input, out int? percent, out ChargingState charging, out bool offline)
    {
        percent = null;
        charging = ChargingState.Unknown;
        offline = false;
        var spec = AulaCatalog.G9;
        if (input.Length < 8 || !input.AsSpan().StartsWith(spec.Signature)) return false;
        // 旧固件全零状态只说明无读数。不可把未知长度误解为旧固件。
        if (!input.AsSpan(spec.Signature.Length).ContainsAnyExcept((byte)0)) return true;
        if (input.Length != spec.Size) return false;
        foreach (var layout in spec.Layouts)
        {
            if (!input.AsSpan().StartsWith(layout.Signature)) continue;
            if (input[layout.Link] > 1) return false;
            offline = input[layout.Link] == 0;
            if (offline) return true;
            var level = input[layout.Level];
            if (level > 100) return false;
            if (level > 0) percent = level;
            return true;
        }
        return false;
    }
}
