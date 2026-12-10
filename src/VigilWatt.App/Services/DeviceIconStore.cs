using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;
using Gdi = System.Drawing;
using Gdi2 = System.Drawing.Drawing2D;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 设备自定义图标图片的存取：导入时缩放归档到数据目录，XAML 与 GDI+ 各取一份缓存。
/// 2026/10/24 03:20:00 Leejangho
/// 只存文件名不存绝对路径——原图被删/挪都不影响；文件名带哈希前缀，换 USB 口仍生效。
/// </summary>
public static class DeviceIconStore
{
    private const int MaxStoredEdge = 256;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, ImageSource?> BitmapCache = new();
    private static readonly Dictionary<string, Gdi.Image?> DrawingCache = new();

    public static string Directory => System.IO.Path.Combine(AppPaths.RootDir, "icons");

    /// <summary>文件名 → 绝对路径；文件不存在返回 null。</summary>
    public static string? Resolve(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var path = System.IO.Path.Combine(Directory, fileName);
        return System.IO.File.Exists(path) ? path : null;
    }

    /// <summary>XAML 用（列表 / 小组件）。</summary>
    public static ImageSource? Bitmap(string? fileName)
    {
        var path = Resolve(fileName);
        if (path == null) return null;
        lock (Gate)
        {
            if (BitmapCache.TryGetValue(path, out var cached)) return cached;
            ImageSource? result;
            try
            {
                var bitmap = new BitmapImage { DecodePixelWidth = MaxStoredEdge };
                bitmap.UriSource = new Uri(path);
                result = bitmap;
            }
            catch (Exception)
            {
                result = null;
            }
            BitmapCache[path] = result;
            return result;
        }
    }

    /// <summary>贴片用；返回**缓存实例，调用方不得 Dispose**，缓存随 <see cref="Delete"/> 释放。</summary>
    public static Gdi.Image? Drawing(string? fileName)
    {
        var path = Resolve(fileName);
        if (path == null) return null;
        lock (Gate)
        {
            if (DrawingCache.TryGetValue(path, out var cached)) return cached;
            Gdi.Image? result;
            try
            {
                var loaded = Gdi.Image.FromFile(path);
                result = loaded;
            }
            catch (Exception)
            {
                result = null;
            }
            DrawingCache[path] = result;
            return result;
        }
    }

    /// <summary>把用户选的图片缩放归档，返回新文件名；失败返回 null。</summary>
    public static string? Import(string deviceId, string sourcePath)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            using var source = Gdi.Image.FromFile(sourcePath);

            int width = source.Width, height = source.Height;
            if (width <= 0 || height <= 0) return null;
            double ratio = Math.Min(1.0, (double)MaxStoredEdge / Math.Max(width, height));
            int targetW = Math.Max(1, (int)Math.Round(width * ratio));
            int targetH = Math.Max(1, (int)Math.Round(height * ratio));

            var fileName = $"{PluginUtils.StableHash(deviceId)}_{DateTime.UtcNow.Ticks}.png";
            var target = System.IO.Path.Combine(Directory, fileName);
            using (var scaled = new Gdi.Bitmap(targetW, targetH, Gdi.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Gdi.Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = Gdi2.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = Gdi2.PixelOffsetMode.HighQuality;
                    g.Clear(Gdi.Color.Transparent);
                    g.DrawImage(source, 0, 0, targetW, targetH);
                }
                scaled.Save(target, Gdi.Imaging.ImageFormat.Png);
            }
            return fileName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>删掉某台设备的旧图片（换图/恢复默认时用），顺带清缓存。</summary>
    public static void Delete(string? fileName)
    {
        var path = Resolve(fileName);
        if (path == null) return;
        lock (Gate)
        {
            BitmapCache.Remove(path);
            if (DrawingCache.Remove(path, out var image)) image?.Dispose();
            try
            {
                System.IO.File.Delete(path);
            }
            catch (Exception)
            {
                // 文件被占用就留着，启动时的 PruneOrphans 会再收一次
            }
        }
    }

    /// <summary>
    /// 删掉没被任何设备引用的图标文件，返回删除数。
    /// 启动时跑一次：换图时旧文件可能因占用而删失败，攒下来就是一堆 PNG 垃圾。
    /// 只删 1 小时前的——避免删掉"刚选好但还没点保存"的那张。
    /// </summary>
    public static int PruneOrphans(IEnumerable<string?> referencedFileNames)
    {
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return 0;
            var keep = new HashSet<string>(
                referencedFileNames.Where(x => !string.IsNullOrWhiteSpace(x))!,
                StringComparer.OrdinalIgnoreCase);
            var cutoff = DateTime.UtcNow.AddHours(-1);
            int removed = 0;
            foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*.png"))
            {
                if (keep.Contains(System.IO.Path.GetFileName(path))) continue;
                if (System.IO.File.GetLastWriteTimeUtc(path) > cutoff) continue;
                Delete(System.IO.Path.GetFileName(path));
                removed++;
            }
            return removed;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
