using System.Text.Json;
using VigilWatt.Core.Models;

namespace VigilWatt.Core.DeviceIcons;

public sealed record BuiltInDeviceIcon(
    string Key,
    string DisplayName,
    string Group,
    IReadOnlyList<string> Paths,
    DeviceKind? LegacyKind);

/// <summary>
/// 功 能： 固定版本的设备图标目录与稳定键映射。
/// 2026/12/19 18:05:00 20211
/// </summary>
public static class BuiltInDeviceIconCatalog
{
    public const string TablerVersion = "3.31.0";
    public const string GenericKey = "device.generic";

    private static readonly IReadOnlyList<BuiltInDeviceIcon> Loaded = Load();
    private static readonly IReadOnlyDictionary<string, BuiltInDeviceIcon> ByKey =
        Loaded.ToDictionary(icon => icon.Key, StringComparer.Ordinal);

    public static IReadOnlyList<BuiltInDeviceIcon> Entries => Loaded;

    public static bool TryGet(string? key, out BuiltInDeviceIcon icon)
    {
        if (!string.IsNullOrWhiteSpace(key))
            return ByKey.TryGetValue(key, out icon!);
        icon = null!;
        return false;
    }

    public static string DefaultKey(DeviceKind kind, string? displayName = null)
    {
        if (kind == DeviceKind.Unknown)
            kind = DeviceKindGuesser.Guess(displayName);
        return kind switch
        {
            DeviceKind.Mouse => "device.mouse",
            DeviceKind.Keyboard => "device.keyboard",
            DeviceKind.Headset => "device.headset",
            DeviceKind.Speaker => "device.speaker",
            DeviceKind.Gamepad => "device.gamepad",
            DeviceKind.Computer => "device.computer",
            DeviceKind.Phone => "device.phone",
            DeviceKind.Tablet => "device.tablet",
            DeviceKind.Watch => "device.watch",
            _ => GenericKey,
        };
    }

    public static string? LegacyKey(DeviceKind kind) =>
        Loaded.FirstOrDefault(icon => icon.LegacyKind == kind)?.Key;

    public static DeviceKind? LegacyKind(string? key) =>
        TryGet(key, out var icon) ? icon.LegacyKind : null;

    public static string NormalizeOrGeneric(string? key) =>
        TryGet(key, out _) ? key! : GenericKey;

    private static IReadOnlyList<BuiltInDeviceIcon> Load()
    {
        var assembly = typeof(BuiltInDeviceIconCatalog).Assembly;
        var resource = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith("device-icons.json", StringComparison.OrdinalIgnoreCase));
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"内置设备图标目录缺失: {resource}");
        var data = JsonSerializer.Deserialize<CatalogData>(
                stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("内置设备图标目录解析失败。");
        if (!string.Equals(data.Version, TablerVersion, StringComparison.Ordinal))
            throw new InvalidOperationException($"内置设备图标版本不是 {TablerVersion}: {data.Version}");
        return data.Icons
            .Select(icon => new BuiltInDeviceIcon(
                icon.Key,
                icon.DisplayName,
                icon.Group,
                icon.Paths,
                ParseKind(icon.LegacyKind)))
            .ToArray();
    }

    private static DeviceKind? ParseKind(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : Enum.Parse<DeviceKind>(text, ignoreCase: false);

    private sealed class CatalogData
    {
        public string Version { get; set; } = "";
        public List<IconData> Icons { get; set; } = new();
    }

    private sealed class IconData
    {
        public string Key { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Group { get; set; } = "";
        public string? LegacyKind { get; set; }
        public List<string> Paths { get; set; } = new();
    }
}
