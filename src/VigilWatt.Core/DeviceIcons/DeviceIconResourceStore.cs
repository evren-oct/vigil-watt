using VigilWatt.Core.Settings;

namespace VigilWatt.Core.DeviceIcons;

/// <summary>
/// 功 能： 管理规范化设备图标文件的原子发布、读取和按引用清理。
/// 2026/12/19 18:40:00 20211
/// </summary>
public sealed class DeviceIconResourceStore
{
    private readonly object _gate = new();

    public DeviceIconResourceStore(string rootDirectory)
    {
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }

    public bool TryRead(string assetId, out byte[] png)
    {
        png = [];
        if (!DeviceIconResolver.IsAssetId(assetId)) return false;
        try
        {
            var path = PathFor(assetId);
            if (!File.Exists(path)) return false;
            var bytes = File.ReadAllBytes(path);
            if (!string.Equals(DeviceIconImageCodec.Hash(bytes), assetId, StringComparison.Ordinal))
                return false;
            png = bytes;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryPublish(StagedDeviceIcon icon, out string error)
    {
        error = "";
        if (!string.Equals(DeviceIconImageCodec.Hash(icon.CanonicalPng), icon.AssetId, StringComparison.Ordinal))
        {
            error = "规范化图片与资源 ID 不一致。";
            return false;
        }

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(RootDirectory);
                string finalPath = PathFor(icon.AssetId);
                if (File.Exists(finalPath))
                    return Verify(finalPath, icon.AssetId, out error);

                string temp = Path.Combine(
                    RootDirectory, $".tmp-{icon.AssetId}-{Guid.NewGuid():N}");
                try
                {
                    using (var stream = new FileStream(
                        temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        stream.Write(icon.CanonicalPng);
                        stream.Flush(flushToDisk: true);
                    }
                    try
                    {
                        File.Move(temp, finalPath, overwrite: false);
                    }
                    catch (IOException) when (File.Exists(finalPath))
                    {
                        return Verify(finalPath, icon.AssetId, out error);
                    }
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }
    }

    public int SweepUnreferenced(IReadOnlySet<string> referencedIds)
    {
        lock (_gate)
        {
            if (!Directory.Exists(RootDirectory)) return 0;
            int deleted = 0;
            foreach (var path in Directory.EnumerateFiles(RootDirectory).ToArray())
            {
                string name = Path.GetFileName(path);
                bool temp = name.StartsWith(".tmp-", StringComparison.Ordinal);
                string? id = !temp && Path.GetExtension(name).Equals(".png", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(name)
                    : null;
                if (!temp && (id == null || !DeviceIconResolver.IsAssetId(id) || referencedIds.Contains(id)))
                    continue;
                try
                {
                    File.Delete(path);
                    deleted++;
                }
                catch
                {
                    // 文件被占用时保留，下次启动再清。
                }
            }
            return deleted;
        }
    }

    public static bool TryGetReferencedAssetIds(
        AppSettings settings, out HashSet<string> referencedIds)
    {
        referencedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var custom in settings.DeviceCustomizations.Values)
        {
            if (custom?.UnparsedIcon.HasValue == true)
                return false;
            if (custom?.Icon == null)
                continue;
            if (!DeviceIconNames.TryParseSource(custom.Icon.Source, out var source))
                return false;
            if (source != DeviceIconSource.Custom) continue;
            if (!DeviceIconResolver.IsAssetId(custom.Icon.AssetId))
                return false;
            referencedIds.Add(custom.Icon.AssetId!);
        }
        return true;
    }

    private string PathFor(string assetId) => Path.Combine(RootDirectory, assetId + ".png");

    private static bool Verify(string path, string expectedId, out string error)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (string.Equals(DeviceIconImageCodec.Hash(bytes), expectedId, StringComparison.Ordinal))
            {
                error = "";
                return true;
            }
            error = "已存在的图标资源内容与哈希不一致。";
            return false;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }
}
