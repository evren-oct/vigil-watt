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
        => DeviceCustomizationResolver.Apply(source, settings.DeviceCustomizations);

    public static ResolvedDeviceIcon ResolveIcon(DeviceStatus source, AppSettings settings) =>
        DeviceIconResolver.Resolve(
            source.Id,
            source.Kind,
            DisplayName(source.Id, source.DisplayName, settings),
            settings.DeviceCustomizations);

    public static string ResolveIconKey(DeviceStatus source, AppSettings settings) =>
        ResolveIcon(source, settings).BuiltInKey;

    public static string DisplayName(string id, string fallback, AppSettings settings) =>
        DeviceCustomizationResolver.DisplayName(id, fallback, settings.DeviceCustomizations);
}
