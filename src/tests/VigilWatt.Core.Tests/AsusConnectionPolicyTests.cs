using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Asus;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： AsusConnectionPolicy —— 耳机接口 0B05:1AFA 记 Inferred 2.4G，其它接口保持空值。
/// 2026/12/11 04:20:00 Leejangho
/// 这条推断决定列表徽标写"2.4G"还是"未知"，见 docs/hardware/brands/asus-rog.md §5。
/// </summary>
public class AsusConnectionPolicyTests
{
    private static HidDeviceInfo Info(ushort pid, ushort page = 0xFF00, ushort usage = 1, byte? reportId = 0xCC)
        => new()
        {
            DevicePath = "test", VendorId = 0x0B05, ProductId = pid,
            UsagePage = page, Usage = usage,
            InputReportLength = 64, OutputReportLength = 64, OutputReportId = reportId,
        };

    private static readonly DateTimeOffset At = new(2026, 12, 11, 4, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Headset_interface_is_inferred_as_24G()
    {
        var value = AsusConnectionPolicy.For(Info(0x1AFA), At);
        Assert.True(value.HasValue);
        Assert.Equal(ConnectionKind.Wireless24G, value.Value);
        Assert.Equal(TelemetrySource.Inferred, value.Source);
    }

    /// <summary>键盘通道（0x1ACE）没有接收器形态的证据，必须留空——徽标显示"未知"比猜错强。</summary>
    [Fact]
    public void Keyboard_interface_has_no_evidence()
    {
        var value = AsusConnectionPolicy.For(Info(0x1ACE, reportId: 0x02), At);
        Assert.False(value.HasValue);
        Assert.Equal(TelemetrySource.Unknown, value.Source);
    }

    /// <summary>同 VID 的其它型号（1B5F 那条 Airoha 耳机）不属于本协议，不能被顺带标成 2.4G。</summary>
    [Fact]
    public void Other_asus_headset_pid_has_no_evidence()
    {
        Assert.False(AsusConnectionPolicy.For(Info(0x1B5F), At).HasValue);
    }
}
