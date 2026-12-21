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
        var status = new DeviceStatus
        {
            Id = "mchose:test",
            Name = "test",
            Source = DeviceSource.Hid24G,
            Protocol = "mchose-0x4d",
            Capabilities = CapabilitySet.Empty,
        };

        plugin.CacheForTest.SetReported(info.DevicePath,
            new MchoseReportedIdentity(0x3837, 0x4026));
        plugin.ApplyIdentityForTest(status, info);
        Assert.Equal(CapabilityState.Supported,
            status.Capabilities.Of(DeviceCapability.BatteryRead));
        Assert.Equal("mchose-0x4d", status.Protocol);

        plugin.CacheForTest.SetReported(info.DevicePath,
            new MchoseReportedIdentity(0x3837, 0x9999));
        plugin.ApplyIdentityForTest(status, info);

        Assert.Equal(CapabilityState.Unverified,
            status.Capabilities.Of(DeviceCapability.BatteryRead));
        Assert.Equal(CapabilityState.Unverified,
            status.Capabilities.Of(DeviceCapability.DpiRead));
    }
}
