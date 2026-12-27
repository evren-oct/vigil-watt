using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Glorious;
using VigilWatt.Core.Plugins.Protocol;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 CORE 2 录制正文和非运行边界。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class GloriousTelemetryTests
{
    [Fact]
    public void AcceptsOnlySuccessfulMouseBatteryReply()
    {
        var engine = ProtocolEngine.Load("VigilWatt.Core.Plugins.Glorious.specs.glorious.protocols.json",
            "VigilWatt.Core.Plugins.Glorious.glorious-catalog.json");
        var spec = engine.SpecOf("core2-feature")!;
        Assert.Equal(SpecImplementation.None, spec.Implementation);
        Assert.Null(spec.Active);
        var body = new byte[64];
        Convert.FromHexString("A100020200830064").CopyTo(body, 0);
        var reading = FrameReader.Read(spec.Passive!, body);
        Assert.Equal(100, reading?.Percent);
        Assert.Equal(ChargingState.Discharging, reading?.Charging);
        for (int i = 0; i < 6; i++)
        {
            body[i] ^= 1;
            Assert.Null(FrameReader.Read(spec.Passive!, body));
            body[i] ^= 1;
        }
        body[7] = 101;
        Assert.Null(FrameReader.Read(spec.Passive!, body));
    }

    [Theory]
    [InlineData("040101019001900000", 1, 400, 400)]
    [InlineData("040102032003200000", 2, 800, 800)]
    [InlineData("040103064006400000", 3, 1600, 1600)]
    [InlineData("0401040C800C800000", 4, 3200, 3200)]
    [InlineData("040106006465900000", 6, 100, 26000)]
    public void ButtonReportPreservesBothAxes(string hex, int stage, int x, int y)
    {
        var report = Convert.FromHexString(hex);
        var result = Core2ButtonRecording.Decode(0x258A, 0x201B, 1, report);
        Assert.Equal(stage, result?.Stage);
        Assert.Equal(x, result?.X);
        Assert.Equal(y, result?.Y);
        Assert.Null(Core2ButtonRecording.Decode(0x258A, 0x2035, 1, report));
        Assert.Null(Core2ButtonRecording.Decode(0x258A, 0x201B, 2, report));
        Assert.Null(Core2ButtonRecording.Decode(0x258A, 0x201B, 1, report[1..]));
    }

    [Theory]
    [InlineData("030101019001900000")]
    [InlineData("040201019001900000")]
    [InlineData("040100019001900000")]
    [InlineData("040107019001900000")]
    [InlineData("040101006301900000")]
    [InlineData("040101019065910000")]
    [InlineData("040101019001900001")]
    public void RejectsMalformedButtonReport(string hex)
    {
        Assert.Null(Core2ButtonRecording.Decode(0x258A, 0x201B, 1, Convert.FromHexString(hex)));
    }
}
