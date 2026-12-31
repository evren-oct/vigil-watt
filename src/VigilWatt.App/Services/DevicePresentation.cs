using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 将用户自定义值应用到设备展示快照。
/// 2026/10/18 12:19:45 20211
/// </summary>
public static class DevicePresentation
{
    public static DeviceStatus Apply(DeviceStatus source, AppSettings settings)
    {
        var copy = source.Clone();
        copy.Name = Name(source, settings);
        return copy;
    }

    public static string Name(DeviceStatus source, AppSettings settings)
    {
        settings.DeviceCustomizations.TryGetValue(source.Id, out var custom);
        var alias = custom?.Name;
        if (!string.IsNullOrWhiteSpace(alias)) return alias;
        if (source.Source is DeviceSource.System or DeviceSource.Ble) return source.DisplayName;
        var plugin = App.Services.Manager.DisplayPlugin(source.Id);
        if (source.Source == DeviceSource.BluetoothClassic && plugin?.Name != "DualSense")
            return source.DisplayName;
        var raw = source.DisplayName == source.Id ? "" : source.DisplayName;
        return DeviceNameFormatter.Format(raw, plugin?.Name ?? "", plugin?.DisplayName ?? "",
            plugin?.DisplayNameEn ?? "", confirmedModel:
                plugin?.Name == "DualSense" || (plugin?.Name == "Logitech" &&
                source.Protocol.StartsWith("Logitech HID++", StringComparison.Ordinal) &&
                !raw.StartsWith("罗技设备 ", StringComparison.Ordinal) && !raw.Contains("Receiver", StringComparison.OrdinalIgnoreCase))).FullName;
    }

    public static ResolvedDeviceIcon ResolveIcon(DeviceStatus source, AppSettings settings) =>
        DeviceIconResolver.Resolve(
            source.Id,
            source.Kind,
            DisplayName(source.Id, source.DisplayName, settings),
            settings.DeviceCustomizations);

    public static string ResolveIconKey(DeviceStatus source, AppSettings settings) =>
        ResolveIcon(source, settings).BuiltInKey;

    public static string DisplayName(string id, string fallback, AppSettings settings) =>
        App.Services.Manager.Find(id) is { } current && current.DisplayName == fallback
            ? Name(current, settings)
            : DeviceCustomizationResolver.DisplayName(id, fallback, settings.DeviceCustomizations);
}
