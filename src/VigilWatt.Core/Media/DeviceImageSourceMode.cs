namespace VigilWatt.Core.Media;

/// <summary>
/// 功 能： 产品图远端源的择优模式。
/// 2026/11/30 10:00:00 20211
/// </summary>
public enum DeviceImageSourceMode
{
    Auto,
    Domestic,
    Overseas,
}

/// <summary>
/// 功 能： 产品图来源模式的设置字符串与界面文案。
/// 2026/11/30 10:00:00 20211
/// </summary>
public static class DeviceImageSourceModes
{
    public const string Auto = "Auto";
    public const string Domestic = "Domestic";
    public const string Overseas = "Overseas";

    public static string Normalize(string? value) => Parse(value).ToString();

    public static DeviceImageSourceMode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "domestic" => DeviceImageSourceMode.Domestic,
        "overseas" => DeviceImageSourceMode.Overseas,
        _ => DeviceImageSourceMode.Auto,
    };

    public static string Describe(DeviceImageSourceMode mode) => mode switch
    {
        DeviceImageSourceMode.Domestic => "优先 123 网盘；不可用时回退海外镜像。",
        DeviceImageSourceMode.Overseas => "优先海外镜像；不可用时回退 123 网盘。",
        _ => "自动在 123 网盘与海外镜像之间择优；一个源失败时回退另一个。",
    };
}
