using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>插件内协议族的执行器类型；型号不参与分派。</summary>
internal enum MchoseProtocolHandler
{
    None,
    KeyboardV1,
    KeyboardV3,
    Mouse4D,
    MouseV2,
    CzBlock,
    Gmouse,
    HeadsetV9,
    HeadsetX9,
    MouseA5,
    K7Ultra,
}

/// <summary>协议名 → 稳定族 / 执行器 / 设备类型。</summary>
internal sealed record MchoseProtocolDescriptor(
    string Protocol,
    MchoseProtocolFamily Family,
    MchoseProtocolHandler Handler,
    DeviceKind Kind);

/// <summary>
/// 功 能： 迈从协议注册表——插件只按协议名取执行器，不再按接口形态或型号路由。
/// 2026/12/13 12:00:00 20211
/// 协议名与族的边界见 docs/hardware/reference/mchose-compatibility-matrix.md §2。
/// </summary>
internal static class MchoseProtocolRegistry
{
    private static readonly Dictionary<string, MchoseProtocolDescriptor> Map = new(StringComparer.Ordinal)
    {
        ["keyboard-v1"] = new("keyboard-v1", MchoseProtocolFamily.KeyboardV1,
            MchoseProtocolHandler.KeyboardV1, DeviceKind.Keyboard),
        ["keyboard-v3"] = new("keyboard-v3", MchoseProtocolFamily.KeyboardV3,
            MchoseProtocolHandler.KeyboardV3, DeviceKind.Keyboard),
        ["qhw"] = new("qhw", MchoseProtocolFamily.Qhw, MchoseProtocolHandler.None, DeviceKind.Keyboard),
        ["cz-block"] = new("cz-block", MchoseProtocolFamily.CzBlock,
            MchoseProtocolHandler.CzBlock, DeviceKind.Keyboard),
        ["mchose-0x4d"] = new("mchose-0x4d", MchoseProtocolFamily.Mouse4D,
            MchoseProtocolHandler.Mouse4D, DeviceKind.Mouse),
        ["mouse-v2"] = new("mouse-v2", MchoseProtocolFamily.MouseV2,
            MchoseProtocolHandler.MouseV2, DeviceKind.Mouse),
        ["gmouse"] = new("gmouse", MchoseProtocolFamily.Gmouse,
            MchoseProtocolHandler.Gmouse, DeviceKind.Mouse),
        ["headset-v9"] = new("headset-v9", MchoseProtocolFamily.HeadsetV9,
            MchoseProtocolHandler.HeadsetV9, DeviceKind.Headset),
        ["headset-x9"] = new("headset-x9", MchoseProtocolFamily.HeadsetX9,
            MchoseProtocolHandler.HeadsetX9, DeviceKind.Headset),
        ["mouse-a5"] = new("mouse-a5", MchoseProtocolFamily.MouseA5,
            MchoseProtocolHandler.MouseA5, DeviceKind.Mouse),
        ["mchose-k7-ultra"] = new("mchose-k7-ultra", MchoseProtocolFamily.K7Ultra,
            MchoseProtocolHandler.K7Ultra, DeviceKind.Mouse),
    };

    public static bool TryGet(string? protocol, out MchoseProtocolDescriptor descriptor)
    {
        if (protocol is not null && Map.TryGetValue(protocol, out var found))
        {
            descriptor = found;
            return true;
        }
        descriptor = null!;
        return false;
    }

    public static MchoseProtocolDescriptor? Of(string? protocol)
        => TryGet(protocol, out var descriptor) ? descriptor : null;

    public static MchoseProtocolFamily FamilyOf(string? protocol)
        => protocol is not null && Map.TryGetValue(protocol, out var descriptor)
            ? descriptor.Family
            : MchoseProtocolFamily.None;

    public static DeviceKind KindOf(string? protocol)
        => protocol is not null && Map.TryGetValue(protocol, out var descriptor)
            ? descriptor.Kind
            : DeviceKind.Unknown;
}
