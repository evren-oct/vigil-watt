using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： Unknown / ReportedUnresolved 不认领、零写入；诊断只靠日志。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseNoWriteUnknownTests
{
    [Fact]
    public void Unknown0x4DInterfaceDoesNotWrite()
    {
        var info = Info(0x3837, 0x4099, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);
        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void ReportedUnresolvedClaimsWithoutWritingOnReprobe()
    {
        var info = Info(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);
        WithMchoseEnabled(() =>
        {
            var plugin = new MchosePlugin();
            plugin.CacheForTest.SetReported(info.DevicePath, new MchoseReportedIdentity(0x3837, 0x9999));
            Assert.NotNull(plugin.ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void CandidateExactDeviceDoesNotWrite()
    {
        var info = Info(0x3837, 0x2023, 0xFF80, 0x0001, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);
        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    private static void WithMchoseEnabled(Action action)
    {
        var settings = AppSettings.Load();
        settings.PluginEnabled.TryGetValue("Mchose", out bool previous);
        settings.PluginEnabled["Mchose"] = true;
        try
        {
            action();
        }
        finally
        {
            settings.PluginEnabled["Mchose"] = previous;
        }
    }

    private static HidDeviceInfo Info(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId)
        => new()
        {
            DevicePath = $"test-{vid:X4}-{pid:X4}-{page:X4}-{usage:X4}-{input}-{output}-{feature}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = input,
            OutputReportLength = output,
            FeatureReportLength = feature,
            OutputReportId = reportId,
        };

    private sealed class TrackingHandle : IDisposable
    {
        private readonly FileStream _stream;

        public TrackingHandle(HidDeviceInfo info)
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            _stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Read, 0, FileOptions.DeleteOnClose);
            Handle = new HidDeviceHandle(info, _stream);
        }

        public HidDeviceHandle Handle { get; }
        public long Length => _stream.Length;
        public void Dispose() => Handle.Dispose();
    }
}
