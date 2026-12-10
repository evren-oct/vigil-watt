using System.Net.Http;

namespace VigilWatt.Core.Media;

/// <summary>一次远端下载的结果；失败时 Error 说明原因，Data 为空。</summary>
public readonly record struct DeviceImageDownloadResult(
    bool Success, byte[]? Data, string? SourceName, DeviceImageFailureKind Failure, string? Error);

/// <summary>下载失败的种类；判断分支看它，不要匹配 Error 里的中文。</summary>
public enum DeviceImageFailureKind
{
    None,
    InvalidPath,
    InsecureSource,
    NotConfigured,
    Http,
    InsecureRedirect,
    TooLarge,
    NotImage,
    Timeout,
    Cancelled,
    Network,
    Other,
}

/// <summary>
/// 功 能： 按来源模式下载产品图，自动在主源与备源之间对冲/回退。
/// 2026/11/30 10:00:00 20211
/// 只接受 HTTPS 与图片魔数；单源超时 5 秒，整体不超过 8 秒。
/// </summary>
public sealed class DeviceImageDownloader : IDisposable
{
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly TimeSpan PerSourceTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HedgeDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan FallbackDelay = TimeSpan.FromMilliseconds(2500);

    private readonly HttpClient _http;
    private readonly IReadOnlyList<DeviceImageSource> _sources;
    private readonly string _userAgent;
    private readonly TimeSpan _hedgeDelay;
    private readonly TimeSpan _fallbackDelay;
    private bool _disposed;

    public DeviceImageDownloader(
        IReadOnlyList<DeviceImageSource> sources,
        HttpMessageHandler? handler = null,
        string? userAgent = null,
        TimeSpan? hedgeDelay = null,
        TimeSpan? fallbackDelay = null)
    {
        _sources = sources;
        _userAgent = string.IsNullOrWhiteSpace(userAgent) ? "VigilWatt" : userAgent.Trim();
        _hedgeDelay = hedgeDelay ?? HedgeDelay;
        _fallbackDelay = fallbackDelay ?? FallbackDelay;
        _http = handler is null
            ? new HttpClient { Timeout = Timeout.InfiniteTimeSpan }
            : new HttpClient(handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<DeviceImageDownloadResult> DownloadAsync(
        string relativePath, string version, DeviceImageSourceMode mode, CancellationToken ct = default)
    {
        if (_disposed) return Fail(DeviceImageFailureKind.Other, "下载器已释放");
        if (!TryEncodePath(relativePath, out var encodedPath))
            return Fail(DeviceImageFailureKind.InvalidPath, "图片路径非法");

        var (preferred, fallback) = PickOrder(mode);
        if (preferred is null) return Fail(DeviceImageFailureKind.NotConfigured, "未配置产品图远端源");
        if (fallback is null)
            return ToResult(await AttemptAsync(preferred, encodedPath, version, ct).ConfigureAwait(false));

        using var raceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fallbackStart = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var preferredTask = AttemptAsync(preferred, encodedPath, version, raceCts.Token);
        _ = preferredTask.ContinueWith(
            task =>
            {
                if (!task.Result.Success) fallbackStart.TrySetResult(true);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        Task gate = mode == DeviceImageSourceMode.Auto
            ? Task.Delay(_hedgeDelay, raceCts.Token)
            : Task.WhenAny(Task.Delay(_fallbackDelay, raceCts.Token), fallbackStart.Task);
        var fallbackTask = RunAfterGateAsync(fallback, gate, encodedPath, version, raceCts.Token);

        var pending = new List<Task<Attempt>> { preferredTask, fallbackTask };
        // 两源都失败时按源顺序各自留因：只报"两个源都不可用"会丢掉"返回的不是图片"这类可诊断信息。
        var failures = new Attempt?[2];
        while (pending.Count > 0)
        {
            var done = (Task<Attempt>)await Task.WhenAny(pending).ConfigureAwait(false);
            pending.Remove(done);
            var result = await done.ConfigureAwait(false);
            if (!result.Success)
            {
                failures[ReferenceEquals(done, fallbackTask) ? 1 : 0] = result;
                continue;
            }

            raceCts.Cancel();
            return ToResult(result);
        }

        // Distinct 只为把两边都"已取消"时的重复去掉；正常失败原因带源名前缀，不会相同。
        var reasons = string.Join("；", failures
            .Select(attempt => attempt?.Error)
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct());
        // 种类按源顺序取第一个非取消的原因：取消是"没试成"，不代表真被拒绝。
        var failure = failures
            .Select(attempt => attempt?.Failure ?? DeviceImageFailureKind.None)
            .FirstOrDefault(kind => kind is not DeviceImageFailureKind.None and not DeviceImageFailureKind.Cancelled);
        if (failure == DeviceImageFailureKind.None && failures.Any(attempt => attempt is not null))
            failure = DeviceImageFailureKind.Cancelled;
        return string.IsNullOrEmpty(reasons)
            ? Fail(failure, "两个源都不可用")
            : new DeviceImageDownloadResult(false, null, null, failure, reasons);
    }

    private async Task<Attempt> RunAfterGateAsync(
        DeviceImageSource source, Task gate, string encodedPath, string version, CancellationToken ct)
    {
        try
        {
            await gate.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Attempt.Fail(DeviceImageFailureKind.Cancelled, "已取消");
        }

        if (ct.IsCancellationRequested) return Attempt.Fail(DeviceImageFailureKind.Cancelled, "已取消");
        return await AttemptAsync(source, encodedPath, version, ct).ConfigureAwait(false);
    }

    private async Task<Attempt> AttemptAsync(
        DeviceImageSource source, string encodedPath, string version, CancellationToken ct)
    {
        if (!TryBuildUrl(source, encodedPath, version, out var uri))
            return Attempt.Fail(DeviceImageFailureKind.InvalidPath, $"{source.Name} 地址非法");

        // 配置里写 http:// 与路径非法是两回事：前者要用户改配置，后者是数据问题。
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return Attempt.Fail(DeviceImageFailureKind.InsecureSource, $"{source.Name} 不是 HTTPS 源");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PerSourceTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.TryAddWithoutValidation("Accept", "image/png,image/jpeg,image/webp,*/*;q=0.5");

            using var response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Attempt.Fail(DeviceImageFailureKind.Http, $"{source.Name} HTTP {(int)response.StatusCode}");

            if (response.RequestMessage?.RequestUri is { } finalUri &&
                !string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return Attempt.Fail(DeviceImageFailureKind.InsecureRedirect, $"{source.Name} 重定向到了非 HTTPS");

            if (response.Content.Headers.ContentLength is > MaxBytes)
                return Attempt.Fail(DeviceImageFailureKind.TooLarge, $"{source.Name} 响应超过 2 MB");

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var data = await ReadAtMostAsync(stream, MaxBytes, timeout.Token).ConfigureAwait(false);
            if (data is null) return Attempt.Fail(DeviceImageFailureKind.TooLarge, $"{source.Name} 响应超过 2 MB");
            if (!IsSupportedImage(data))
                return Attempt.Fail(DeviceImageFailureKind.NotImage, $"{source.Name} 返回的不是图片");
            return Attempt.Ok(data, source.Name);
        }
        catch (OperationCanceledException)
        {
            return timeout.IsCancellationRequested
                ? Attempt.Fail(DeviceImageFailureKind.Timeout, $"{source.Name} 超时")
                : Attempt.Fail(DeviceImageFailureKind.Cancelled, "已取消");
        }
        catch (HttpRequestException ex)
        {
            return Attempt.Fail(DeviceImageFailureKind.Network, $"{source.Name} 网络错误: {ex.Message}");
        }
        catch (Exception ex)
        {
            return Attempt.Fail(DeviceImageFailureKind.Other, $"{source.Name} 下载失败: {ex.Message}");
        }
    }

    private (DeviceImageSource? Preferred, DeviceImageSource? Fallback) PickOrder(DeviceImageSourceMode mode)
    {
        var pan = _sources.FirstOrDefault(s => s.Name.Contains("123", StringComparison.OrdinalIgnoreCase));
        var r2 = _sources.FirstOrDefault(s => s.Name.Contains("R2", StringComparison.OrdinalIgnoreCase));
        if (pan is null && r2 is null) return (null, null);
        if (pan is null) return (r2, null);
        if (r2 is null) return (pan, null);
        return mode == DeviceImageSourceMode.Overseas ? (r2, pan) : (pan, r2);
    }

    private static bool TryBuildUrl(
        DeviceImageSource source, string encodedPath, string version, out Uri uri)
    {
        var url = $"{source.BaseUrl.TrimEnd('/')}/{encodedPath}";
        if (!string.IsNullOrWhiteSpace(version))
            url += "?v=" + Uri.EscapeDataString(version.Trim());
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            uri = null!;
            return false;
        }
        uri = parsed;
        return true;
    }

    private static bool TryEncodePath(string relativePath, out string encoded)
    {
        encoded = "";
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        var normalized = relativePath.Replace('\\', '/').TrimStart('/');
        if (Path.IsPathRooted(normalized)) return false;

        var parts = normalized.Split('/');
        if (parts.Length == 0) return false;
        foreach (var part in parts)
        {
            if (part.Length == 0 || part is "." or "..") return false;
            if (part.Contains('?') || part.Contains('#') || part.Contains(':')) return false;
            if (part.Any(char.IsControl)) return false;
        }

        encoded = string.Join("/", parts.Select(Uri.EscapeDataString));
        return true;
    }

    private static async Task<byte[]?> ReadAtMostAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > maxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static bool IsSupportedImage(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return true;

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return true;

        return data.Length >= 12 &&
               data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
               data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P';
    }

    private static DeviceImageDownloadResult ToResult(Attempt attempt) =>
        attempt.Success
            ? new DeviceImageDownloadResult(true, attempt.Data, attempt.SourceName, DeviceImageFailureKind.None, null)
            : new DeviceImageDownloadResult(false, null, null, attempt.Failure, attempt.Error);

    private static DeviceImageDownloadResult Fail(DeviceImageFailureKind kind, string error) =>
        new(false, null, null, kind, error);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _http.Dispose();
    }

    private readonly record struct Attempt(
        bool Success, byte[]? Data, string? SourceName, DeviceImageFailureKind Failure, string? Error)
    {
        public static Attempt Ok(byte[] data, string source) =>
            new(true, data, source, DeviceImageFailureKind.None, null);

        public static Attempt Fail(DeviceImageFailureKind kind, string error) =>
            new(false, null, null, kind, error);
    }
}
