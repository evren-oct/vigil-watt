using System.Text.Json;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 覆盖设备外观事务的合并、失败回滚和原始字段保留。
/// 2026/12/19 18:10:00 20211
/// </summary>
public sealed class AppSettingsTransactionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "VigilWatt.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public AppSettingsTransactionTests()
    {
        Directory.CreateDirectory(_root);
        _path = Path.Combine(_root, "settings.json");
    }

    [Fact]
    public void TransactionReadsLatestDiskAndSurvivesFollowingSave()
    {
        var settings = new AppSettings { LogLevel = "Info" };
        Assert.True(AppSettings.SaveAt(_path, settings, out _));

        settings.LogLevel = "Debug";
        Assert.True(AppSettings.SaveAt(_path, settings, out _));

        Assert.True(AppSettings.TryUpdateDeviceCustomizationAt(
            _path, settings, "device-1",
            custom =>
            {
                custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.glasses"));
                return custom.HasValues();
            },
            out _));

        settings.LogLevel = "Error";
        Assert.True(AppSettings.SaveAt(_path, settings, out _));

        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        var root = document.RootElement;
        Assert.Equal("Error", root.GetProperty("LogLevel").GetString());
        Assert.Equal(
            "device.glasses",
            root.GetProperty("DeviceCustomizations")
                .GetProperty("device-1")
                .GetProperty("Icon")
                .GetProperty("Key")
                .GetString());
    }

    [Fact]
    public async Task ConcurrentUnrelatedSaveAndIconTransactionBothRemain()
    {
        var settings = new AppSettings { LogLevel = "Info" };
        Assert.True(AppSettings.SaveAt(_path, settings, out _));
        settings.LogLevel = "Error";
        using var gate = new ManualResetEventSlim(false);

        var save = Task.Run(() =>
        {
            gate.Wait();
            return AppSettings.SaveAt(_path, settings, out _);
        });
        var icon = Task.Run(() =>
        {
            gate.Wait();
            return AppSettings.TryUpdateDeviceCustomizationAt(
                _path, settings, "device-1",
                custom =>
                {
                    custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.earbuds"));
                    return true;
                },
                out _);
        });
        gate.Set();

        Assert.True(await save);
        Assert.True(await icon);
        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal("Error", document.RootElement.GetProperty("LogLevel").GetString());
        Assert.Equal(
            "device.earbuds",
            document.RootElement.GetProperty("DeviceCustomizations")
                .GetProperty("device-1")
                .GetProperty("Icon")
                .GetProperty("Key")
                .GetString());
    }

    [Fact]
    public void CorruptSnapshotStopsTransactionWithoutOverwritingFile()
    {
        const string broken = "{ broken";
        File.WriteAllText(_path, broken);
        var live = new AppSettings();

        var saved = AppSettings.TryUpdateDeviceCustomizationAt(
            _path, live, "device-1",
            custom =>
            {
                custom.SetIconSelection(DeviceIconSelection.Auto());
                return true;
            },
            out _);

        Assert.False(saved);
        Assert.Equal(broken, File.ReadAllText(_path));
        Assert.Empty(live.DeviceCustomizations);
    }

    [Fact]
    public void CorruptSnapshotAlsoBlocksOrdinarySave()
    {
        const string broken = "{ broken";
        File.WriteAllText(_path, broken);

        Assert.False(AppSettings.SaveAt(_path, new AppSettings(), out _));
        Assert.Equal(broken, File.ReadAllText(_path));
    }

    [Fact]
    public void MissingSnapshotIsAllowedAsFirstStart()
    {
        var live = new AppSettings();

        var saved = AppSettings.TryUpdateDeviceCustomizationAt(
            _path, live, "device-1",
            custom =>
            {
                custom.SetIconSelection(DeviceIconSelection.Auto());
                return true;
            },
            out _);

        Assert.True(saved);
        Assert.True(File.Exists(_path));
        Assert.True(live.DeviceCustomizations.ContainsKey("device-1"));
    }

    [Fact]
    public void ProductImagePatchPreservesIndependentIconSelection()
    {
        var settings = new AppSettings();
        settings.DeviceCustomizations["device-1"] = new DeviceCustomization { Name = "Desk" };
        settings.DeviceCustomizations["device-1"].SetIconSelection(
            DeviceIconSelection.BuiltIn("device.earbuds"));
        Assert.True(AppSettings.SaveAt(_path, settings, out _));

        Assert.True(AppSettings.TryUpdateDeviceCustomizationAt(
            _path, settings, "device-1",
            custom =>
            {
                custom.ImageKey = "color-pink-side";
                return custom.HasValues();
            },
            out _));

        var current = settings.DeviceCustomizations["device-1"];
        Assert.Equal("Desk", current.Name);
        Assert.Equal("device.earbuds", current.Icon?.Key);
        Assert.Equal("color-pink-side", current.ImageKey);
    }

    [Fact]
    public void WriteFailureKeepsDiskAndMemoryAtOldValue()
    {
        var live = new AppSettings();
        live.DeviceCustomizations["device-1"] = new DeviceCustomization();
        live.DeviceCustomizations["device-1"].SetIconSelection(
            DeviceIconSelection.BuiltIn("device.mouse"));
        Assert.True(AppSettings.SaveAt(_path, live, out _));
        Directory.CreateDirectory(_path + ".tmp");

        var saved = AppSettings.TryUpdateDeviceCustomizationAt(
            _path, live, "device-1",
            custom =>
            {
                custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.keyboard"));
                return true;
            },
            out _);

        Assert.False(saved);
        Assert.Equal(
            "device.mouse",
            live.DeviceCustomizations["device-1"].Icon?.Key);
        using var document = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal(
            "device.mouse",
            document.RootElement.GetProperty("DeviceCustomizations")
                .GetProperty("device-1")
                .GetProperty("Icon")
                .GetProperty("Key")
                .GetString());
    }

    [Fact]
    public void UnrelatedDeviceUpdatePreservesUnknownRootDeviceAndIconJson()
    {
        const string json = """
            {
              "LogLevel": "Info",
              "FutureRoot": { "value": 7 },
              "DeviceCustomizations": {
                "device-1": {
                  "Name": "Future",
                  "FutureDevice": { "value": 8 },
                  "Icon": { "Source": "FutureSource", "FutureIcon": [1, 2] }
                }
              }
            }
            """;
        File.WriteAllText(_path, json);
        var live = new AppSettings();

        var saved = AppSettings.TryUpdateDeviceCustomizationAt(
            _path, live, "device-2",
            custom =>
            {
                custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.glasses"));
                return true;
            },
            out _);

        Assert.True(saved);
        var written = File.ReadAllText(_path);
        Assert.Contains("\"FutureRoot\"", written);
        Assert.Contains("\"FutureDevice\"", written);
        Assert.Contains("\"FutureSource\"", written);
        Assert.Contains("\"FutureIcon\"", written);
    }

    [Fact]
    public void MalformedIconDoesNotBreakWholeSettingsLoad()
    {
        const string json = """
            {
              "LogLevel": "Warn",
              "DeviceCustomizations": {
                "device-1": {
                  "Name": "Still loaded",
                  "Icon": { "Source": 42 }
                }
              }
            }
            """;
        File.WriteAllText(_path, json);

        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;

        Assert.Equal("Warn", settings.LogLevel);
        Assert.Equal("Still loaded", settings.DeviceCustomizations["device-1"].Name);
        Assert.True(settings.DeviceCustomizations["device-1"].HasUnparsedIcon);
        settings.LogLevel = "Error";
        Assert.True(AppSettings.SaveAt(_path, settings, out _));
        Assert.Contains("\"Source\":42", File.ReadAllText(_path).Replace(" ", ""));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // 临时目录清理失败不掩盖测试结果。
        }
    }
}
