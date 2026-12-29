using VigilWatt.Core.SystemTelemetry;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 排除非目标来源和单位，真实零值保留。
/// 2026/12/26 21:55:00 Codex
/// </summary>
public class SensorReaderTests
{
    [Fact]
    public void DriverCsv_PreservesZeroAndPartialSupport()
    {
        var result = SensorReader.ParseNvidia("0, 44, 13.25\r\n1, [N/A], 0\n2, NaN, -1\n");
        Assert.Equal(3, result.Length);
        Assert.Equal(44d, result[0].Value);
        Assert.Equal(13.25, result[1].Value);
        Assert.Equal(0d, result[2].Value);
        Assert.True(result[2].Power);
    }

    [Fact]
    public void Parse_UsesOnlyRecognizedReadings()
    {
        var readings = SensorReader.Parse("""
            {"Children":[
              {"SensorId":"/intelcpu/0/temperature/0","Text":"CPU Package","Type":"Temperature","Value":"42,5 °C"},
              {"SensorId":"/gpu-nvidia/0/power/0","Text":"GPU Package","Type":"Power","Value":"0 W"},
              {"SensorId":"/gpu-amd/0/temperature/1","Text":"GPU Core","Type":"Temperature","Value":"90 °F"},
              {"SensorId":"/board/0/temperature/0","Text":"CPU Package","Type":"Temperature","Value":"52 °C"}
            ]}
            """);
        Assert.Equal(2, readings.Length);
        Assert.Equal(42.5, readings[0].Value);
        Assert.Equal(0d, readings[1].Value);
    }

    [Fact]
    public void SupplementalPowerKeepsItsOwnSourceAndDoesNotDuplicateTemperature()
    {
        var local = new SensorReader.Reading("/gpu-nvidia/0/temperature/0", "GPU Core", "GPU", false, 40);
        var values = SensorReader.Combine([local], SensorReader.ParseNvidia("0, 42, 20\n1, 48, 25"));
        Assert.Equal(3, values.Length);
        Assert.Equal(local, Assert.Single(values, x => !x.Power));
        Assert.All(values.Skip(1), x => Assert.StartsWith("SMI/", x.Id));
    }
}
