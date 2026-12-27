using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 自报身份变化后不继承旧型号能力；接收器身份不冒充本体能力。
/// 2026/12/21 21:55:00 20211
/// </summary>
public sealed class MchoseCapabilityIdentityTests
{
    [Fact]
    public void ReportedIdentityChange_ClearsOldCapabilitiesAndProtocol()
    {
        var info = new HidDeviceInfo
        {
            DevicePath = "mchose-identity-change",
            VendorId = 0x3837,
            ProductId = 0x1018,
            UsagePage = 0xFF01,
            Usage = 0x0001,
            InputReportLength = 64,
            OutputReportLength = 64,
            OutputReportId = 0x4D,
        };
        var plugin = new MchosePlugin();
        using var handle = new HidDeviceHandle(info, new MemoryStream());
        var status = new DeviceStatus
        {
            Id = "mchose:test",
            Name = "test",
            Source = DeviceSource.Hid24G,
            Protocol = "mchose-0x4d",
            Capabilities = CapabilitySet.Empty,
            Pointer = new PointerTelemetry
            {
                DpiX = TelemetryValue<int>.Reported(1600, DateTimeOffset.Now),
            },
        };

        plugin.CacheForTest.SetReported(handle,
            new MchoseReportedIdentity(0x3837, 0x4026));
        plugin.ApplyIdentityForTest(status, handle);
        Assert.Equal(CapabilityState.Supported,
            status.Capabilities.Of(DeviceCapability.BatteryRead));
        Assert.Equal("mchose-0x4d", status.Protocol);
        status.SessionId = handle.SessionId;
        status.BatteryPercent = 90;
        status.RecordBatterySample();
        status.Charging = ChargingState.Charging;
        var late = status.Clone();
        var published = status.Clone();
        Assert.True(published.Pointer.HasAny);

        plugin.CacheForTest.SetReported(handle,
            new MchoseReportedIdentity(0x3837, 0x9999));
        plugin.ApplyIdentityForTest(status, handle);

        Assert.Equal(CapabilityState.Unverified,
            status.Capabilities.Of(DeviceCapability.BatteryRead));
        Assert.Equal(CapabilityState.Unverified,
            status.Capabilities.Of(DeviceCapability.DpiRead));
        Assert.Equal("", status.Protocol);
        Assert.False(status.Pointer.HasAny);
        DeviceStatusMerger.Apply(published, status);
        Assert.Empty(published.Protocol);
        Assert.True(published.Capabilities.IsEmpty);
        Assert.False(published.Pointer.HasAny);
        Assert.Equal(status.Reported, published.Reported);
        Assert.Null(published.BatteryPercent);
        Assert.Equal(ChargingState.Unknown, published.Charging);
        Assert.Equal(default(DateTimeOffset), published.BatterySampleAt);
        DeviceStatusMerger.Apply(published, late);
        Assert.Null(published.BatteryPercent);
        status.BatteryPercent = 15;
        status.RecordBatterySample();
        DeviceStatusMerger.Apply(published, status);
        DeviceStatusMerger.Apply(published, late);
        Assert.Equal(15, published.BatteryPercent);
    }
}
