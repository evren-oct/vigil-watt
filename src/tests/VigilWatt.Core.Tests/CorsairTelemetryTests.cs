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

    [Fact]
    public void WiredSweepRejectsWrongPropertyReceiverAndUnsupportedStatus()
    {
        var rate = Body("080201");
        var stage = Body("08024F");
        var response = Body("00020004");
        Assert.Equal(1000, BragiRecording.RateHz(rate, response));
        Assert.Equal(0, BragiRecording.StageIndex(stage, Body("00020000")));
        Assert.Null(BragiRecording.StageIndex(rate, response));
        Assert.Null(BragiRecording.RateHz(stage, response));
        Assert.Null(BragiRecording.RateHz(Body("090201"), Body("01020004")));
        Assert.Null(BragiRecording.RateHz(rate, Body("00020504")));
        Assert.Null(BragiRecording.RateHz(rate, Body("00020008")));
        Assert.Null(BragiRecording.StageIndex(stage, Body("00020005")));
        Assert.Null(BragiRecording.StageIndex(stage, Body("00020000000100")));
        Assert.Null(BragiRecording.RateHz(rate, Body("00020004000080")));
        Assert.Null(BragiRecording.RateHz(rate, response[..^1]));
        rate[^1] = 1;
        Assert.Null(BragiRecording.RateHz(rate, response));
    }

    [Fact]
    public void NeverTruncateUpperPropertyBytes()
    {
        var level = Body("08020F");
        var state = Body("080210");
        Assert.Null(BragiRecording.Decode(level, Body("0002000C030100"), state, Body("00020001")));
        var parsed = BragiRecording.Decode(level, Body("0002000C03"), state, Body("00020001000100"));
        Assert.Equal(ChargingState.Unknown, parsed?.Charging);
    }
}
