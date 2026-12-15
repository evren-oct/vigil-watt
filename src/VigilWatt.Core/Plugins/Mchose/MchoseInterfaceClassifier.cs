using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>协议族：兼容矩阵的稳定分类；一个族可以有多个型号，但不按型号分叉。</summary>
public enum MchoseProtocolFamily
{
    /// <summary>未知协议，不能进入运行分派。</summary>
    None,

    /// <summary>BY / V1 会话键盘。</summary>
    KeyboardV1,

    /// <summary>64 字节 0x4D 变体键盘。</summary>
    KeyboardV3,

    /// <summary>CZ 分块读键盘。</summary>
    CzBlock,

    /// <summary>QHW 目录分派名；运行时不直接使用。</summary>
    Qhw,

    /// <summary>4D / Vb 鼠标命令通道。</summary>
    Mouse4D,

    /// <summary>V2 / E2 被动鼠标。</summary>
    MouseV2,

    /// <summary>Gmouse 主动查询鼠标。</summary>
    Gmouse,

    /// <summary>V9 Pro 耳机。</summary>
    HeadsetV9,

    /// <summary>X9 耳机。</summary>
    HeadsetX9,

    /// <summary>A5 Feature 鼠标。</summary>
    MouseA5,

    /// <summary>K7 Ultra Feature 鼠标。</summary>
    K7Ultra,
}

/// <summary>
/// 功 能： 协议族与设备类型的兼容查询入口；接口归属已迁到 MchoseIdentityResolver。
/// 2026/12/13 12:00:00 20211
/// 本类不再做形态猜测，避免“目录命中后再按长度兜底”的第二套判据。
/// </summary>
public static class MchoseInterfaceClassifier
{
    public static MchoseProtocolFamily FamilyOf(string? protocol)
        => MchoseProtocolRegistry.FamilyOf(protocol);

    public static DeviceKind KindOf(string? protocol)
        => MchoseProtocolRegistry.KindOf(protocol);
}
