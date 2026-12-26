using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Corsair;
using VigilWatt.Core.Plugins.Protocol;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Bragi 配对录制与拒绝错误属性。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class CorsairTelemetryTests
{
    private static byte[] Body(string hex)
    {
        var bytes = new byte[64];
        Convert.FromHexString(hex).CopyTo(bytes, 0);
        return bytes;
    }

    [Fact]
    public void OnlyDecodesPairedGets()
    {
        var engine = ProtocolEngine.Load("VigilWatt.Core.Plugins.Corsair.specs.corsair.protocols.json",
            "VigilWatt.Core.Plugins.Corsair.corsair-catalog.json");
        Assert.Equal(SpecImplementation.None, engine.SpecOf("bragi-get")!.Implementation);
        var level = Body("08020F");
        var state = Body("080210");
        var battery = Body("0002000C03");
        var charging = Body("00020001");
        var parsed = BragiRecording.Decode(level, battery, state, charging);
        Assert.Equal(78, parsed?.Percent);
        Assert.Equal(ChargingState.Charging, parsed?.Charging);
        Assert.Null(BragiRecording.Decode(state, battery, level, charging));
        Assert.Null(BragiRecording.Decode(level, battery[..^1], state, charging));
        Assert.Null(BragiRecording.Decode(level, Body("000200E903"), state, charging));
        Assert.Null(BragiRecording.Decode(level, Body("0002010C03"), state, charging));
    }
}
