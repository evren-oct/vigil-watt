using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从未收录/未验证接口的探测零写入；Pending 只允许 0x0900 身份查询。
/// 2026/12/13 12:00:00 20211
/// 用临时文件当 HID 输入，文件长度变化即“确实发过帧”。
/// </summary>
public sealed class MchoseProbeZeroWriteTests
{
    [Fact]
    public void UnknownMouseV2_ProbeDoesNotWrite()
    {
        var info = Info(0x3837, 0x4099, 0xFF00, 0x0002, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void UnknownKeyboardV1_ProbeDoesNotWrite()
    {
        var info = Info(0x3837, 0x2027, 0xFF02, 0x0002, 20, 20, 0, 0x13);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void KeyboardV3Pending_WritesOnlyIdentityQueryWithFlagsOneAndThree()
    {
        var info = Info(0x3837, 0x1015, 0xFF80, 0x0001, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.NotNull(new MchosePlugin().ProbeForTest(fake.Handle));
            var bytes = fake.ReadAll();
            Assert.Equal(Mchose0x4DCodec.FrameLength * 2, bytes.Length);
            Assert.Equal(0x01, bytes[2]);
            Assert.Equal(0x03, bytes[Mchose0x4DCodec.FrameLength + 2]);
            Assert.Equal(0x00, bytes[4]);
            Assert.Equal(0x09, bytes[5]);
            Assert.Equal(0x00, bytes[Mchose0x4DCodec.FrameLength + 4]);
            Assert.Equal(0x09, bytes[Mchose0x4DCodec.FrameLength + 5]);
        });
    }

    [Fact]
    public void Shared0x4DPending_WritesOnlyIdentityQuery()
    {
        var info = Info(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.NotNull(new MchosePlugin().ProbeForTest(fake.Handle));
            var bytes = fake.ReadAll();
            Assert.NotEmpty(bytes);
            Assert.Equal(0, bytes.Length % Mchose0x4DCodec.FrameLength);
            for (int offset = 0; offset < bytes.Length; offset += Mchose0x4DCodec.FrameLength)
            {
                Assert.Equal(Mchose0x4DCodec.ReportId, bytes[offset]);
                Assert.Equal(0x00, bytes[offset + 4]);
                Assert.Equal(0x09, bytes[offset + 5]);
            }
        });
    }

    [Fact]
    public void G3V2WrongInterface_ProbeDoesNotWrite()
    {
        var info = Info(0x3837, 0x4245, 0xFF06, 0x0002, 64, 64, 0, 0x00);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void UnverifiedA5_ProbeDoesNotWrite()
    {
        var info = Info(0x3837, 0x100C, 0xFF01, 0x0001, 0, 0, 21, 0x00);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            var probe = new MchosePlugin().ProbeForTest(fake.Handle);
            Assert.NotNull(probe);
            Assert.Equal("mouse-a5", probe.Value.Protocol);
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void K7UltraWrongInterface_ProbeDoesNotWrite()
    {
        var info = Info(0x3837, 0x1001, 0xFF02, 0x0001, 0, 0, 21, 0x11);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void SharedK7UltraPid_IsNotRuntime()
    {
        var info = Info(0x5253, 0x1020, 0xFF01, 0x0001, 0, 0, 21, 0x11,
            "MCHOSE K7 Ultra");
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.Null(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void VerifiedKeyboard_PluginDisabled_ProbeDoesNotWrite()
    {
        var info = Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13);
        using var fake = new TrackingHandle(info);

        WithMchoseDisabled(() =>
        {
            Assert.NotNull(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.Equal(0, fake.Length);
        });
    }

    [Fact]
    public void VerifiedKeyboard_PluginEnabled_ProbeStillWritesSessionFrame()
    {
        var info = Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13);
        using var fake = new TrackingHandle(info);

        WithMchoseEnabled(() =>
        {
            Assert.NotNull(new MchosePlugin().ProbeForTest(fake.Handle));
            Assert.True(fake.Length > 0, "已验证键盘在插件开启时应继续尝试写会话帧");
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

    private static void WithMchoseDisabled(Action action)
    {
        var settings = AppSettings.Load();
        settings.PluginEnabled.TryGetValue("Mchose", out bool previous);
        settings.PluginEnabled["Mchose"] = false;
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
        ushort input, ushort output, ushort feature, byte reportId, string? product = null)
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
            Product = product ?? "",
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

        public byte[] ReadAll()
        {
            _stream.Position = 0;
            var bytes = new byte[(int)_stream.Length];
            int read = 0;
            while (read < bytes.Length)
            {
                int chunk = _stream.Read(bytes, read, bytes.Length - read);
                if (chunk <= 0) break;
                read += chunk;
            }
            return bytes;
        }

        public void Dispose() => Handle.Dispose();
    }
}
