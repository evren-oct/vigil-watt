namespace VigilWatt.Core.Media;

/// <summary>一个可下载产品图的远端根地址。</summary>
public sealed record DeviceImageSource(string Name, string BaseUrl);

/// <summary>
/// 功 能： 产品图远端源的默认地址与开发期覆盖。
/// 2026/11/30 10:00:00 20211
/// R2 地址已填；123 直链空间当前要求登录，暂不启用。空值会被跳过。
/// </summary>
public static class DeviceImageSources
{
    // 123 直链空间复制文件夹直链仍要求登录，且无空 Referer 设置；暂不启用，绑定域名并验证匿名访问后再填。
    public const string Pan123Base = "";
    public const string R2Base = "https://pub-aef31c7c5eaa4a48910f887ded23f032.r2.dev/device-images";

    public const string Pan123Env = "VIGILWATT_IMAGE_123_BASE";
    public const string R2Env = "VIGILWATT_IMAGE_R2_BASE";

    public static IReadOnlyList<DeviceImageSource> CreateDefault()
    {
        var sources = new List<DeviceImageSource>();
        Add(sources, "123", Environment.GetEnvironmentVariable(Pan123Env), Pan123Base);
        Add(sources, "R2", Environment.GetEnvironmentVariable(R2Env), R2Base);
        return sources;
    }

    private static void Add(List<DeviceImageSource> sources, string name, string? overrideUrl, string fallback)
    {
        var url = string.IsNullOrWhiteSpace(overrideUrl) ? fallback : overrideUrl.Trim();
        if (string.IsNullOrWhiteSpace(url) || url.Contains("REPLACE-ME", StringComparison.OrdinalIgnoreCase))
            return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;
        sources.Add(new DeviceImageSource(name, url.TrimEnd('/')));
    }
}
