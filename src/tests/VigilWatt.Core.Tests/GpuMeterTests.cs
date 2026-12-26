using VigilWatt.Core.SystemTelemetry;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证进程相加，引擎取最大值，物理卡保持隔离。
/// 2026/12/26 21:42:00 Codex
/// </summary>
public class GpuMeterTests
{
    [Fact]
    public void Aggregate_SeparatesEnginesAndCards()
    {
        var cards = GpuMeter.Aggregate([
            ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 30),
            ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 40),
            ("pid_2_luid_0x0_0x1_phys_0_eng_1_engtype_3D", 50),
            ("pid_3_luid_0x0_0x1_phys_1_eng_0_engtype_3D", 110),
            ("invalid", 81)]);
        Assert.Equal(2, cards.Count);
        Assert.Equal(70d, cards["0x0_0x1_phys_0"]);
        Assert.Equal(100d, cards["0x0_0x1_phys_1"]);
    }
}
