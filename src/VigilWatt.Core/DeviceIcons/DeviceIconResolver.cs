using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;

namespace VigilWatt.Core.DeviceIcons;

/// <summary>
/// 功 能： 按设备类型和独立图标选择得到实际显示的内置键。
/// 2026/12/19 18:05:00 20211
/// </summary>
public static class DeviceIconResolver
{
    public static ResolvedDeviceIcon Resolve(
        string deviceId, DeviceKind kind, string? displayName,
        IReadOnlyDictionary<string, DeviceCustomization>? customizations)
    {
        var automatic = BuiltInDeviceIconCatalog.DefaultKey(kind, displayName);
        if (customizations == null || !customizations.TryGetValue(deviceId, out var custom))
            return new ResolvedDeviceIcon(automatic, null, DeviceIconColorMode.Original);

        if (custom.Icon != null)
        {
            if (!DeviceIconNames.TryParseSource(custom.Icon.Source, out var source))
                return new ResolvedDeviceIcon(automatic, null, DeviceIconColorMode.Original);
            if (source == DeviceIconSource.Custom &&
                IsAssetId(custom.Icon.AssetId) &&
                DeviceIconNames.TryParseColorMode(custom.Icon.ColorMode, out var mode))
                return new ResolvedDeviceIcon(automatic, custom.Icon.AssetId, mode);
            if (source == DeviceIconSource.BuiltIn &&
                BuiltInDeviceIconCatalog.TryGet(custom.Icon.Key, out var icon))
                return new ResolvedDeviceIcon(icon.Key, null, DeviceIconColorMode.Original);
            return new ResolvedDeviceIcon(automatic, null, DeviceIconColorMode.Original);
        }

        if (custom.UnparsedIcon.HasValue)
            return new ResolvedDeviceIcon(automatic, null, DeviceIconColorMode.Original);
        if (custom.IconKind is not { } legacy)
            return new ResolvedDeviceIcon(automatic, null, DeviceIconColorMode.Original);
        return new ResolvedDeviceIcon(
            BuiltInDeviceIconCatalog.LegacyKey(legacy) ?? automatic,
            null,
            DeviceIconColorMode.Original);
    }

    public static string ResolveKey(string deviceId, DeviceKind kind, string? displayName,
        IReadOnlyDictionary<string, DeviceCustomization>? customizations) =>
        Resolve(deviceId, kind, displayName, customizations).BuiltInKey;

    public static bool IsAssetId(string? value) =>
        value is { Length: 64 } &&
        value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');
}

public sealed record ResolvedDeviceIcon(
    string BuiltInKey,
    string? CustomAssetId,
    DeviceIconColorMode CustomColorMode)
{
    public bool IsCustom => CustomAssetId != null;
}
