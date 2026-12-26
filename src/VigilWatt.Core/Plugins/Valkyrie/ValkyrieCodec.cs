using VigilWatt.Core.Plugins.Ganss;

namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能：区分 VK99 接收器和同接口的主动查询键盘。
/// 2026/10/25 12:00:00 xliu
/// 2026/12/26 15:00:00 Codex 只认实测接收器产品名。
/// </summary>
internal static class ValkyrieCodec
{
    internal const ushort VendorId = GanssCodec.VendorId;
    internal const ushort Vk99Pid = GanssCodec.ProductId;

    internal static bool IsSupportedInterface(ushort vendorId, ushort productId, string product,
        ushort usagePage, ushort usage, ushort inputLength, ushort outputLength, byte? reportId)
        => string.Equals(product?.Trim(), "VK99Pro Wireless Receiver", StringComparison.OrdinalIgnoreCase)
           && GanssCodec.MatchesBatteryInterface(vendorId, productId, usagePage, usage,
               inputLength, outputLength, reportId);
}
