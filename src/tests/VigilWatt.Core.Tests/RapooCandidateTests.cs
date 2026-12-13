using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Rapoo;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 雷柏候选判定——目录命中与未收录 PID 的形态兜底。
/// 2026/12/03 22:30:00 20211
/// 严格目录开关未启用时，未知 PID 仍按注册协议顺序识别。
/// </summary>
public sealed class RapooCandidateTests
{
    private static readonly RapooPlugin Plugin = new();

    private static HidDeviceInfo Info(ushort vid, ushort pid, ushort page = 0xFF00,
        ushort usage = 0x0002, ushort length = 19)
        => new()
        {
            DevicePath = $"test-{vid:X4}-{pid:X4}-{page:X4}-{usage:X4}-{length}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = length,
            OutputReportLength = length,
        };

    [Fact]
    public void KnownPid_IsAccepted()
        => Assert.True(Plugin.IsCandidateForTest(Info(0x24AE, 0x1412)));

    [Fact]
    public void UnknownPid_KeepsShapeFallback()
        => Assert.True(Plugin.IsCandidateForTest(Info(0x24AE, 0x9999)));

    [Fact]
    public void NonRapooVid_IsRejected()
        => Assert.False(Plugin.IsCandidateForTest(Info(0x046D, 0xC548, 0xFF00, 0x0001)));
}
