using System.Reflection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VigilWatt.Core.Media;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;
using Windows.Storage.Streams;

namespace VigilWatt.App.Services;

/// <summary>取图失败的原因；详情页只在 <see cref="DownloadFailed"/> 时提示，其余属于“本来就没图”。</summary>
public enum DeviceImageLoadFailure
{
    None,
    OnlineDisabled,
    DownloadFailed,
}

/// <summary>一次取图的结局：Image 为空时 Failure 说明能不能给用户看提示。</summary>
public readonly record struct DeviceImageLoadResult(
    ImageSource? Image, DeviceImageLoadFailure Failure, string? Error)
{
    public static DeviceImageLoadResult None => default;

    public static DeviceImageLoadResult Ok(ImageSource image) =>
        new(image, DeviceImageLoadFailure.None, null);
}

/// <summary>
/// 功 能： 把设备图片包接到详情页：本地优先、版本缓存、远端按需下载。
/// 2026/11/12 20:05:00 20211；2026/11/30 加远端双源与缓存；2026/12/01 失败带原因
/// 图片只在详情页用；列表、托盘、贴片和小组件仍走 DeviceIconFactory 的几何图标。
/// </summary>
public sealed class DeviceImageService : IDisposable
{
    private static readonly TimeSpan FailureTtl = TimeSpan.FromMinutes(5);

    private readonly Lazy<DeviceImageCatalog> _builtIn;
    private readonly Lazy<DeviceImageCatalog> _user;
    private readonly DeviceImageDownloader _downloader;
    private readonly DispatcherQueue? _dispatcher;
    private readonly string _version;
    private readonly string _cacheRoot;
    private readonly Dictionary<string, ImageSource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<DeviceImageLoadResult>> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset At, string? Error)> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private CancellationTokenSource _cacheCts = new();
    private long _cacheGeneration;
    private DeviceImageSourceMode _lastMode = (DeviceImageSourceMode)(-1);
    private bool _disposed;

    public DeviceImageService()
    {
        _version = ResolveVersion();
        _cacheRoot = Path.Combine(AppPaths.RootDir, "device-images-cache", _version);
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        var sources = DeviceImageSources.CreateDefault();
        _downloader = new DeviceImageDownloader(sources, userAgent: $"VigilWatt/{_version}");

        var builtInRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "device-images");
        var userRoot = Path.Combine(AppPaths.RootDir, "device-images");
        _builtIn = new Lazy<DeviceImageCatalog>(() => Load("内置", builtInRoot, requireLocalFiles: false));
        _user = new Lazy<DeviceImageCatalog>(() => Load("用户", userRoot, requireLocalFiles: true));

        if (sources.Count == 0)
            Log.Warn("产品图远端源未配置：只使用本地用户图与已有缓存");
        else
            Log.Info("产品图远端源: " + string.Join(" + ", sources.Select(source => source.Name)));
        _ = Task.Run(CleanupOldCacheRoots);
    }

    private static DeviceImageCatalog Load(string label, string root, bool requireLocalFiles)
    {
        var catalog = DeviceImageCatalog.Load(
            root, message => Log.Warn(message), requireLocalFiles);
        Log.Info($"设备图片包（{label}）: {catalog.Count} 个型号");
        return catalog;
    }

    public bool TryResolve(DeviceStatus device, string? colorKey, out DeviceImageAsset asset)
        => _user.Value.TryResolve(device, colorKey, out asset)
           || _builtIn.Value.TryResolve(device, colorKey, out asset);

    public IReadOnlyList<DeviceImageAsset> GetOptions(DeviceStatus device)
    {
        if (_user.Value.TryGetOptions(device, out var options)) return options;
        return _builtIn.Value.TryGetOptions(device, out options) ? options : [];
    }

    /// <summary>内存里已有解码结果时直接取；详情页刷新时先走这条，避免图标闪一下。</summary>
    public bool TryGetCachedImage(DeviceImageAsset asset, int decodeWidth, out ImageSource image)
    {
        image = null!;
        var path = LocalPath(asset);
        if (path is null) return false;
        lock (_gate)
        {
            if (!_cache.TryGetValue(ImageKey(path, decodeWidth), out var found)) return false;
            image = found;
            return true;
        }
    }

    /// <summary>同一路径只解码一次；远端未命中时才发请求，失败静默返回 null。</summary>
    public async Task<ImageSource?> GetImageAsync(
        DeviceImageAsset asset, int decodeWidth, CancellationToken ct = default)
        => (await LoadAsync(asset, decodeWidth, ct).ConfigureAwait(false)).Image;

    /// <summary>带原因的取图：区分“本来没图”与“下载失败”，只有后者值得打扰用户。</summary>
    public async Task<DeviceImageLoadResult> LoadAsync(
        DeviceImageAsset asset, int decodeWidth, CancellationToken ct = default)
    {
        if (_disposed) return DeviceImageLoadResult.None;
        if (TryGetCachedImage(asset, decodeWidth, out var cached)) return DeviceImageLoadResult.Ok(cached);

        var local = LocalPath(asset);
        if (local is not null)
        {
            var image = await DecodeFileAsync(local, decodeWidth, ct).ConfigureAwait(false);
            if (image is not null)
            {
                CacheImage(local, decodeWidth, image);
                return DeviceImageLoadResult.Ok(image);
            }
            if (asset.IsUserOverride) return DeviceImageLoadResult.None;
            if (string.Equals(local, CachePath(asset), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(local); } catch { /* 下次重下 */ }
            }
        }

        if (asset.IsUserOverride || string.IsNullOrWhiteSpace(asset.RemoteRelativePath))
            return DeviceImageLoadResult.None;

        var settings = App.Services.Settings;
        if (!settings.DeviceImagesOnline)
            return new DeviceImageLoadResult(null, DeviceImageLoadFailure.OnlineDisabled, "已关闭联网下载");

        var mode = DeviceImageSourceModes.Parse(settings.DeviceImageSourceMode);
        ResetFailuresIfModeChanged(mode);

        var cachePath = CachePath(asset);
        if (cachePath is null) return DeviceImageLoadResult.None;
        if (File.Exists(cachePath))
        {
            var image = await DecodeFileAsync(cachePath, decodeWidth, ct).ConfigureAwait(false);
            if (image is not null)
            {
                CacheImage(cachePath, decodeWidth, image);
                return DeviceImageLoadResult.Ok(image);
            }
        }

        var key = $"{asset.RemoteRelativePath}|{decodeWidth}";
        Task<DeviceImageLoadResult>? existing;
        lock (_gate) _inflight.TryGetValue(key, out existing);
        if (existing is not null) return await existing.ConfigureAwait(false);

        var task = LoadRemoteAsync(asset, cachePath, decodeWidth, mode, ct);
        lock (_gate) _inflight[key] = task;
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate) _inflight.Remove(key);
        }
    }

    private async Task<DeviceImageLoadResult> LoadRemoteAsync(
        DeviceImageAsset asset, string cachePath, int decodeWidth,
        DeviceImageSourceMode mode, CancellationToken ct)
    {
        if (IsFailureCached(asset.RemoteRelativePath, out var cachedError))
            return new DeviceImageLoadResult(null, DeviceImageLoadFailure.DownloadFailed, cachedError);

        var cacheCts = _cacheCts;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cacheCts.Token);
        var generation = Interlocked.Read(ref _cacheGeneration);
        var result = await _downloader
            .DownloadAsync(asset.RemoteRelativePath, _version, mode, linked.Token)
            .ConfigureAwait(false);

        if (linked.IsCancellationRequested) return DeviceImageLoadResult.None;
        if (!result.Success || result.Data is null)
        {
            MarkFailure(asset.RemoteRelativePath, result.Error);
            return new DeviceImageLoadResult(null, DeviceImageLoadFailure.DownloadFailed, result.Error);
        }

        if (generation != Interlocked.Read(ref _cacheGeneration)) return DeviceImageLoadResult.None;
        try
        {
            await WriteCacheAsync(cachePath, result.Data, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return DeviceImageLoadResult.None;
        }
        catch (Exception ex)
        {
            Log.Warn($"产品图缓存写入失败 {cachePath}: {ex.Message}");
            return new DeviceImageLoadResult(null, DeviceImageLoadFailure.DownloadFailed, "缓存写入失败");
        }

        var image = await DecodeAsync(result.Data, decodeWidth).ConfigureAwait(false);
        if (image is null)
        {
            try { File.Delete(cachePath); } catch { /* 下次重下 */ }
            return new DeviceImageLoadResult(null, DeviceImageLoadFailure.DownloadFailed, "图片解码失败");
        }
        CacheImage(cachePath, decodeWidth, image);
        Log.Info($"产品图已下载（{result.SourceName}）: {asset.RemoteRelativePath}");
        return DeviceImageLoadResult.Ok(image);
    }

    private async Task<ImageSource?> DecodeFileAsync(string path, int decodeWidth, CancellationToken ct)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return await DecodeAsync(data, decodeWidth).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"设备图片加载失败 {path}: {ex.Message}");
            return null;
        }
    }

    private async Task<ImageSource?> DecodeAsync(byte[] data, int decodeWidth)
    {
        if (_dispatcher is { } dispatcher && !dispatcher.HasThreadAccess)
        {
            var tcs = new TaskCompletionSource<ImageSource?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            if (!dispatcher.TryEnqueue(() => _ = DecodeOnDispatcherAsync(data, decodeWidth, tcs)))
                return null;
            return await tcs.Task.ConfigureAwait(false);
        }

        return await DecodeCoreAsync(data, decodeWidth).ConfigureAwait(false);
    }

    private static async Task DecodeOnDispatcherAsync(
        byte[] data, int decodeWidth, TaskCompletionSource<ImageSource?> tcs)
    {
        try
        {
            tcs.TrySetResult(await DecodeCoreAsync(data, decodeWidth).ConfigureAwait(true));
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }
    }

    private static async Task<ImageSource?> DecodeCoreAsync(byte[] data, int decodeWidth)
    {
        var stream = new InMemoryRandomAccessStream();
        try
        {
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(data);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var bitmap = new BitmapImage { DecodePixelWidth = decodeWidth };
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        finally
        {
            stream.Dispose();
        }
    }

    private void CacheImage(string path, int decodeWidth, ImageSource image)
    {
        lock (_gate) _cache[ImageKey(path, decodeWidth)] = image;
    }

    private string? LocalPath(DeviceImageAsset asset)
    {
        if (asset.IsUserOverride) return Existing(asset.ThumbnailPath ?? asset.ImagePath);

        var cachePath = CachePath(asset);
        if (cachePath is not null && File.Exists(cachePath)) return cachePath;
        return Existing(asset.ThumbnailPath ?? asset.ImagePath);
    }

    private static string? Existing(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;

    private string? CachePath(DeviceImageAsset asset)
    {
        if (string.IsNullOrWhiteSpace(asset.RemoteRelativePath)) return null;
        try
        {
            var root = Path.GetFullPath(_cacheRoot);
            var full = Path.GetFullPath(Path.Combine(
                root, asset.RemoteRelativePath.Replace('/', Path.DirectorySeparatorChar)));
            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root
                : root + Path.DirectorySeparatorChar;
            return full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ? full : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task WriteCacheAsync(string path, byte[] data, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp, data, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* 清理失败不致命 */ }
            throw;
        }
    }

    public long GetCacheSize()
    {
        try
        {
            if (!Directory.Exists(_cacheRoot)) return 0;
            return Directory.EnumerateFiles(_cacheRoot, "*", SearchOption.AllDirectories)
                .Sum(path => new FileInfo(path).Length);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>清空当前版本的下载缓存；返回释放的字节数。被占用的文件留给下次启动清理。</summary>
    public async Task<long> ClearCacheAsync()
    {
        if (_disposed) return 0;
        var freed = GetCacheSize();
        Interlocked.Increment(ref _cacheGeneration);
        var oldCts = _cacheCts;
        _cacheCts = new CancellationTokenSource();
        oldCts.Cancel();

        lock (_gate)
        {
            _cache.Clear();
            _inflight.Clear();
            _failed.Clear();
        }

        var root = _cacheRoot;
        var marker = CacheClearMarker;
        await Task.Run(() =>
        {
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
                if (File.Exists(marker)) File.Delete(marker);
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
                    File.WriteAllText(marker, DateTimeOffset.Now.ToString("O"));
                }
                catch { /* 连标记都写不进时只能等用户再次清理 */ }
                Log.Warn($"产品图缓存清理失败 {root}: {ex.Message}");
            }
        }).ConfigureAwait(false);
        return freed;
    }

    /// <summary>设置页改来源后清掉失败记忆，下一次打开详情页立即按新顺序重试。</summary>
    public void NotifySettingsChanged()
    {
        lock (_gate) _failed.Clear();
    }

    /// <summary>详情页点“重试”时只清这一张图的失败记忆，绕过 5 分钟冷却。</summary>
    public void ClearFailure(DeviceImageAsset asset)
    {
        if (string.IsNullOrWhiteSpace(asset.RemoteRelativePath)) return;
        lock (_gate) _failed.Remove(asset.RemoteRelativePath);
    }

    private bool IsFailureCached(string key, out string? error)
    {
        lock (_gate)
        {
            if (_failed.TryGetValue(key, out var entry) && DateTimeOffset.UtcNow - entry.At < FailureTtl)
            {
                error = entry.Error;
                return true;
            }
            _failed.Remove(key);
            error = null;
            return false;
        }
    }

    private void MarkFailure(string key, string? error)
    {
        lock (_gate) _failed[key] = (DateTimeOffset.UtcNow, error);
        Log.Warn($"产品图下载失败 {key}: {error}");
    }

    private void ResetFailuresIfModeChanged(DeviceImageSourceMode mode)
    {
        lock (_gate)
        {
            if (_lastMode == mode) return;
            _lastMode = mode;
            _failed.Clear();
        }
    }

    private void CleanupOldCacheRoots()
    {
        try
        {
            var parent = Path.GetDirectoryName(_cacheRoot);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return;
            foreach (var dir in Directory.EnumerateDirectories(parent))
            {
                if (string.Equals(
                        Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar),
                        Path.GetFullPath(_cacheRoot).TrimEnd(Path.DirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                try { Directory.Delete(dir, true); }
                catch (Exception ex) { Log.Warn($"旧产品图缓存清理失败 {dir}: {ex.Message}"); }
            }

            var marker = CacheClearMarker;
            if (!File.Exists(marker)) return;
            try
            {
                if (Directory.Exists(_cacheRoot)) Directory.Delete(_cacheRoot, true);
                File.Delete(marker);
                Log.Info("上次未完成的产品图缓存清理已补做");
            }
            catch (Exception ex)
            {
                Log.Warn($"补做产品图缓存清理失败: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"产品图缓存目录扫描失败: {ex.Message}");
        }
    }

    private static string ResolveVersion()
    {
        var version = typeof(DeviceImageService).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? "dev";
        var plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string(version.Where(ch => !invalid.Contains(ch)).ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "dev" : safe;
    }

    private static string ImageKey(string path, int decodeWidth) => $"{path}|{decodeWidth}";

    private string CacheClearMarker =>
        Path.Combine(Path.GetDirectoryName(_cacheRoot) ?? "", _version + ".clear");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _downloader.Dispose();
        _cacheCts.Cancel();
        _cacheCts.Dispose();
    }
}
