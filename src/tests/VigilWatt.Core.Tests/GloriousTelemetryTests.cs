using VigilWatt.Core.Models;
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
}
