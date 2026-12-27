using System.Text;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Haute;
using VigilWatt.Core.Plugins.Logitech;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能：用内存传输验证只读识别顺序、撤销和缓存命中。
/// 2026/12/27 17:00:00 Codex
/// </summary>
public sealed class HauteProtocolTests
{
    [Theory]
    [InlineData(true, true, "F8FAF9F9")]
    [InlineData(true, false, "F8")]
    [InlineData(false, true, "")]
    public async Task FeatureOnly(bool enabled, bool firmware, string expected)
    {
        var info = new HidDeviceInfo
        {
            DevicePath = @"\\?\hid#vid_054c&pid_0ce6#offline", VendorId = 0x054C,
            ProductId = 0x0CE6, UsagePage = 1, Usage = 5, FeatureReportLength = 64,
        };
        var calls = new List<byte>();
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream)
        {
            FeatureReaderForTest = (id, length) =>
            {
                calls.Add(id);
                var data = new byte[length];
                data[0] = id;
                if (id == 0xF8 && firmware) Encoding.ASCII.GetBytes("Haute42 ").CopyTo(data, 1);
                if (id == 0xFA) data[1] = 1;
                if (id == 0xF9) data[12] = 45;
                return data;
            },
        };
        var plugin = new HautePlugin { OpenForTest = _ => handle };
        var settings = AppSettings.Load().PluginEnabled;
        bool old = settings[plugin.Name];
        try
        {
            settings[plugin.Name] = enabled;
            var found = await plugin.AttachAsync([info], new DeviceClaimRegistry());
            if (enabled && firmware)
            {
                Assert.Equal(45, Assert.Single(found).BatteryPercent);
                Assert.False(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
                Assert.Null(handle.GetFeature(0xFA, ActiveOperation.BatteryRead));
                plugin.Poll();
                plugin.Poll();
                settings[plugin.Name] = false;
                Assert.Null(handle.GetFeature(0xF9, ActiveOperation.BatteryRead));
                Assert.Equal(0L, stream.Length);
            }
            else Assert.Empty(found);
            Assert.Equal(expected, Convert.ToHexString(calls.ToArray()));
        }
        finally
        {
            plugin.Detach();
            settings[plugin.Name] = old;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void CachedFeatureDoesNotSubmit(byte index)
    {
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(new HidDeviceInfo
        {
            DevicePath = "offline-feature", OutputReportLength = 7, InputReportLength = 7,
            OutputReportId = 0x10,
        }, stream);
        using var io = new HidppIO(handle) { WritesAllowed = () => true };
        var slot = new LogitechPlugin.FeatureSlot { Index = index };
        Assert.Equal(index, slot.Resolve(io, 1, 0x1004));
        Assert.Equal(0L, stream.Length);
    }
}
