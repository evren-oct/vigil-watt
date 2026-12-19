namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能： 瓦尔基里 VK99 接收器的接口认领判据与品牌名匹配（纯逻辑，便于单测）。
/// 2026/10/25 12:00:00 xliu
/// 帧解析复用 <see cref="Ganss.GanssCodec.TryParse"/>：两者是同一 VIA 风格 33 字节协议家族，
/// VK99 的自发推送帧与 GANSS 的查询响应帧同构（见 docs/hardware/valkyrie.md §2）。
/// </summary>
public static class ValkyrieCodec
{
    /// <summary>USB-IF 把 0x05AC 分配给 Apple；VK99 接收器（Sonix 方案）沿用该号，与 GANSS 同 VID/PID，不是笔误。</summary>
    public const ushort VendorId = 0x05AC;
    public const ushort Vk99Pid = 0x024F;

    /// <summary>电量推送走的厂商集合（与 GANSS 相同，实测接收器自报全部相关接口均为此指纹）。</summary>
    public const ushort PushUsagePage = 0xFF60;
    public const ushort PushUsage = 0x0061;
    public const int HidReportLength = 33;

    /// <summary>
    /// 产品名含 VK99 / VALKYRIE 即认（实测自报 <c>VK99Pro Wireless Receiver</c>）。
    /// <c>05AC:024F</c> + <c>0xFF60/0x0061</c> + 33/33B 是整个 VIA 风格家族的公共指纹（GANSS、狼蛛 F108 Pro 同款），
    /// **唯一能分品牌的就是产品名**——名字缺失时宁可认领失败，也不冒认别人的设备。
    /// </summary>
    public static bool LooksLikeValkyrie(string product)
        => product.Contains("VK99", StringComparison.OrdinalIgnoreCase)
           || product.Contains("VALKYRIE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 全量认领判据：VID/PID + 产品名 + usage + 33/33 报告长度 + 输出 report ID 为 0。
    /// 与 <see cref="Ganss.GanssCodec.IsSupportedInterface"/> 的差别只在身份判据：
    /// 那边是 mi_03 路径段或 GANSS 产品名（二选一），这边是产品名**必备**——
    /// VK99 实测自报品牌名，靠它把同指纹的 GANSS 挡在外面（反向守卫见 GanssCodec 里的 LooksLikeValkyrie 排除）。
    /// </summary>
    public static bool IsSupportedInterface(ushort vendorId, ushort productId, string product,
        ushort usagePage, ushort usage, ushort inputLength, ushort outputLength, byte? reportId)
        => vendorId == VendorId && productId == Vk99Pid
           && LooksLikeValkyrie(product)
           && usagePage == PushUsagePage && usage == PushUsage
           && inputLength == HidReportLength && outputLength == HidReportLength
           && reportId == 0;
}
