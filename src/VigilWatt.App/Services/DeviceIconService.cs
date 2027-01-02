using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Settings;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;
using Gdi = System.Drawing;
using Gdi2 = System.Drawing.Drawing2D;
using GdiImaging = System.Drawing.Imaging;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Services;

/// <summary>已解码的上传源图与其界面预览 PNG；裁剪只读 Source，不重新解码。</summary>
public sealed record LoadedDeviceIcon(DecodedDeviceIcon Source, byte[] PreviewPng);

/// <summary>
/// 功 能： 设备自定义图标的导入、发布、缓存和 XAML/GDI+ 统一渲染入口。
/// 2026/12/19 18:40:00 20211
/// </summary>
public sealed class DeviceIconService
{
    private const int MaxCacheEntries = 128;
    private readonly DeviceIconResourceStore _store;
    private readonly Dictionary<string, byte[]> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _rasterCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();
    private readonly object _gate = new();

    public DeviceIconService(string rootDirectory)
    {
        _store = new DeviceIconResourceStore(rootDirectory);
    }

    public void Sweep(AppSettings settings)
    {
        if (!AppSettings.LastLoadSucceeded) return;
        if (!DeviceIconResourceStore.TryGetReferencedAssetIds(settings, out var referenced))
            return;
        _store.SweepUnreferenced(referenced);
    }

    public async Task<LoadedDeviceIcon> LoadAsync(StorageFile file, CancellationToken ct = default)
    {
        using var stream = await file.OpenReadAsync().AsTask(ct);
        if (stream.Size == 0 || stream.Size > DeviceIconImageCodec.MaxInputBytes)
            throw new InvalidDataException(Strings.Current.Get("S_d550ae0559"));
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        uint loaded = await reader.LoadAsync((uint)stream.Size).AsTask(ct);
        if (loaded != stream.Size)
            throw new InvalidDataException(Strings.Current.Get("S_259af65325"));
        var bytes = new byte[checked((int)stream.Size)];
        reader.ReadBytes(bytes);
        var source = await DeviceIconImageImporter.DecodeAsync(bytes, ct);
        var preview = DeviceIconImageCodec.CreatePreviewPng(source.Bgra, source.Width, source.Height);
        return new LoadedDeviceIcon(source, preview);
    }

    /// <summary>按裁剪区域生成规范化图标并放入待发布缓存；replaceAssetId 是同一张源图上一次裁剪的产物。</summary>
    public StagedDeviceIcon Stage(LoadedDeviceIcon loaded, DeviceIconCrop crop, string? replaceAssetId = null)
    {
        var staged = DeviceIconImageImporter.CreateStaged(loaded.Source, crop);
        lock (_gate)
        {
            if (replaceAssetId != null && !string.Equals(replaceAssetId, staged.AssetId, StringComparison.Ordinal))
                RemovePendingLocked(replaceAssetId);
            _pending[staged.AssetId] = staged.CanonicalPng;
        }
        return staged;
    }

    public void DiscardPending(IEnumerable<string> assetIds, string? keepAssetId = null) =>
        DiscardPending(assetIds, keepAssetId, null);

    public void DiscardPending(IEnumerable<string> assetIds, string? keepAssetId, string? keepAssetId2)
    {
        lock (_gate)
        {
            foreach (var assetId in assetIds)
            {
                if (string.Equals(assetId, keepAssetId, StringComparison.Ordinal) ||
                    string.Equals(assetId, keepAssetId2, StringComparison.Ordinal)) continue;
                RemovePendingLocked(assetId);
            }
        }
    }

    private void RemovePendingLocked(string assetId)
    {
        _pending.Remove(assetId);
        string prefix = assetId + "|";
        foreach (var key in _rasterCache.Keys
                     .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                     .ToArray())
            _rasterCache.Remove(key);
    }

    public BitmapImage PreviewBitmap(byte[] png)
    {
        var bitmap = new BitmapImage();
        _ = LoadBitmapAsync(bitmap, png);
        return bitmap;
    }

    public StagedDeviceIcon? TryGetStaged(string? assetId)
    {
        if (!DeviceIconResolver.IsAssetId(assetId)) return null;
        byte[]? bytes;
        lock (_gate)
        {
            if (!_pending.TryGetValue(assetId!, out bytes) && !_store.TryRead(assetId!, out bytes))
                return null;
        }
        return new StagedDeviceIcon(assetId!, bytes, DeviceIconImageCodec.NormalizedSize,
            DeviceIconImageCodec.NormalizedSize);
    }

    public bool TryPublish(StagedDeviceIcon staged, out string error)
    {
        lock (_gate) _pending[staged.AssetId] = staged.CanonicalPng;
        return _store.TryPublish(staged, out error);
    }

    public FrameworkElement Scaled(ResolvedDeviceIcon icon, Color color, double size)
    {
        if (!icon.IsCustom) return DeviceIconFactory.Scaled(icon.BuiltInKey, color, size);
        var source = BitmapSource(icon, color, Math.Max(16, (int)Math.Ceiling(size * 2)));
        if (source == null) return DeviceIconFactory.Scaled(icon.BuiltInKey, color, size);
        return new Image
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Source = source,
        };
    }

    public FrameworkElement Boxed(ResolvedDeviceIcon icon, Color fill, Color color, double size)
    {
        if (!icon.IsCustom) return DeviceIconFactory.Boxed(icon.BuiltInKey, fill, color, size);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(fill),
            Padding = new Thickness(2),
            Child = Scaled(icon, color, size - 4),
        };
    }

    public FrameworkElement Hero(ResolvedDeviceIcon icon, Color color, double size) =>
        icon.IsCustom
            ? Scaled(icon, color, size)
            : DeviceIconFactory.Hero(icon.BuiltInKey, color, size);

    public void DrawGlyph(Gdi.Graphics graphics, ResolvedDeviceIcon icon, Gdi.Color color, Gdi.RectangleF box)
    {
        if (!icon.IsCustom)
        {
            DeviceIconFactory.DrawGlyph(graphics, icon.BuiltInKey, color, box);
            return;
        }
        int pixels = Math.Max(16, (int)Math.Ceiling(Math.Min(box.Width, box.Height)));
        var png = GetRaster(icon, Color.FromArgb(color.A, color.R, color.G, color.B), pixels);
        if (png == null)
        {
            DeviceIconFactory.DrawGlyph(graphics, icon.BuiltInKey, color, box);
            return;
        }
        using var stream = new MemoryStream(png);
        using var bitmap = new Gdi.Bitmap(stream);
        graphics.DrawImage(bitmap, box);
    }

    private BitmapImage? BitmapSource(ResolvedDeviceIcon icon, Color color, int pixels)
    {
        var png = GetRaster(icon, color, pixels);
        if (png == null) return null;
        var bitmap = new BitmapImage();
        _ = LoadBitmapAsync(bitmap, png);
        return bitmap;
    }

    private static async Task LoadBitmapAsync(BitmapImage target, byte[] png)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            await target.SetSourceAsync(stream);
        }
        catch
        {
            // 图片加载失败时上层已有内置图标回退，不把异步解码异常带到 UI 线程。
        }
    }

    private byte[]? GetRaster(ResolvedDeviceIcon icon, Color color, int pixels)
    {
        if (icon.CustomAssetId == null) return null;
        string colorKey = icon.CustomColorMode == DeviceIconColorMode.Battery
            ? color.ToString()
            : "original";
        string key = $"{icon.CustomAssetId}|{icon.CustomColorMode}|{colorKey}|{pixels}";
        lock (_gate)
        {
            if (_rasterCache.TryGetValue(key, out var cached)) return cached;
        }

        byte[]? source;
        lock (_gate)
        {
            if (!_pending.TryGetValue(icon.CustomAssetId, out source) &&
                !_store.TryRead(icon.CustomAssetId, out source))
                return null;
        }

        try
        {
            using var input = new MemoryStream(source);
            using var original = new Gdi.Bitmap(input);
            using var output = new Gdi.Bitmap(pixels, pixels, GdiImaging.PixelFormat.Format32bppArgb);
            using (var graphics = Gdi.Graphics.FromImage(output))
            {
                graphics.Clear(Gdi.Color.Transparent);
                graphics.CompositingMode = Gdi2.CompositingMode.SourceCopy;
                graphics.CompositingQuality = Gdi2.CompositingQuality.HighQuality;
                graphics.InterpolationMode = Gdi2.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = Gdi2.PixelOffsetMode.HighQuality;
                graphics.SmoothingMode = Gdi2.SmoothingMode.HighQuality;
                graphics.DrawImage(original, new Gdi.Rectangle(0, 0, pixels, pixels));
            }
            if (icon.CustomColorMode == DeviceIconColorMode.Battery)
                TintBitmap(output, color);

            using var png = new MemoryStream();
            output.Save(png, GdiImaging.ImageFormat.Png);
            var result = png.ToArray();
            lock (_gate)
            {
                _rasterCache[key] = result;
                _cacheOrder.Enqueue(key);
                while (_cacheOrder.Count > MaxCacheEntries)
                {
                    string old = _cacheOrder.Dequeue();
                    _rasterCache.Remove(old);
                }
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    private static void TintBitmap(Gdi.Bitmap bitmap, Color color)
    {
        var rect = new Gdi.Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, GdiImaging.ImageLockMode.ReadWrite, GdiImaging.PixelFormat.Format32bppArgb);
        try
        {
            int count = Math.Abs(data.Stride) * bitmap.Height;
            var bytes = new byte[count];
            Marshal.Copy(data.Scan0, bytes, 0, count);
            for (int i = 0; i < bytes.Length; i += 4)
            {
                byte alpha = bytes[i + 3];
                if (alpha == 0)
                {
                    bytes[i] = bytes[i + 1] = bytes[i + 2] = bytes[i + 3] = 0;
                    continue;
                }
                bytes[i] = color.B;
                bytes[i + 1] = color.G;
                bytes[i + 2] = color.R;
                bytes[i + 3] = alpha;
            }
            Marshal.Copy(bytes, 0, data.Scan0, count);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
