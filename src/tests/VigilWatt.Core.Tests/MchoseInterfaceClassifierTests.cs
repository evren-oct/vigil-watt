using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从协议族映射与运行目录完整性；接口归属已改由 MchoseIdentityResolver 验证。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseInterfaceClassifierTests
{
    [Theory]
    [InlineData("keyboard-v1", MchoseProtocolFamily.KeyboardV1)]
    [InlineData("keyboard-v3", MchoseProtocolFamily.KeyboardV3)]
    [InlineData("cz-block", MchoseProtocolFamily.CzBlock)]
    [InlineData("qhw", MchoseProtocolFamily.Qhw)]
    [InlineData("mchose-0x4d", MchoseProtocolFamily.Mouse4D)]
    [InlineData("mouse-v2", MchoseProtocolFamily.MouseV2)]
    [InlineData("gmouse", MchoseProtocolFamily.Gmouse)]
    [InlineData("headset-v9", MchoseProtocolFamily.HeadsetV9)]
    [InlineData("headset-x9", MchoseProtocolFamily.HeadsetX9)]
    [InlineData("mouse-a5", MchoseProtocolFamily.MouseA5)]
    [InlineData("mchose-k7-ultra", MchoseProtocolFamily.K7Ultra)]
    public void ProtocolNamesMapToStableFamilies(string protocol, MchoseProtocolFamily expected)
        => Assert.Equal(expected, MchoseInterfaceClassifier.FamilyOf(protocol));

    [Fact]
    public void UnknownProtocolHasNoFamily()
        => Assert.Equal(MchoseProtocolFamily.None, MchoseInterfaceClassifier.FamilyOf("unknown"));

    [Fact]
    public void CatalogEntriesExposeFamilies()
    {
        Assert.True(MchoseDeviceCatalog.TryGet(0x3837, 0x4026, out var a5));
        Assert.Equal(MchoseProtocolFamily.Mouse4D, a5.Family);

        Assert.True(MchoseDeviceCatalog.TryGet(0x3837, 0x1001, out var k7));
        Assert.Equal(MchoseProtocolFamily.K7Ultra, k7.Family);

        Assert.True(MchoseDeviceCatalog.TryGet(0x291D, 0x385D, out var v9));
        Assert.Equal(MchoseProtocolFamily.HeadsetV9, v9.Family);
    }

    [Fact]
    public void EveryRuntimeCatalogEntryHasKnownFamily()
    {
        Assert.All(MchoseDeviceCatalog.Entries,
            entry => Assert.NotEqual(MchoseProtocolFamily.None, entry.Family));
        Assert.All(MchoseDeviceCatalog.TransportEntries,
            entry => Assert.NotEqual(MchoseProtocolFamily.None, entry.Family));
    }

    [Fact]
    public void SharedDongleIsTransportNotDevice()
    {
        Assert.False(MchoseDeviceCatalog.TryGet(0x3837, 0x1018, out _));
        Assert.True(MchoseDeviceCatalog.TryGetTransport(0x3837, 0x1018, out var transport));
        Assert.Equal("mchose:0x4d-dongle-1018", transport.Id);
        Assert.Equal("mchose-0x4d", transport.Protocol);
    }

    [Fact]
    public void CandidateAliasDoesNotEnterRuntime()
    {
        Assert.False(MchoseDeviceCatalog.TryGetTransport(0x3837, 0x1017, out _));
    }

    [Fact]
    public void KeyboardV3RuntimeOnlyHasCapturedModels()
    {
        foreach (ushort pid in new ushort[] { 0x2023, 0x2024 })
            Assert.False(MchoseDeviceCatalog.TryGet(0x3837, pid, out _));

        foreach (ushort pid in new ushort[] { 0x2025, 0x2026, 0x2029, 0x202A })
        {
            Assert.True(MchoseDeviceCatalog.TryGet(0x3837, pid, out var entry));
            Assert.Equal(MchoseProtocolFamily.KeyboardV3, entry.Family);
        }
    }

    [Fact]
    public void K7UltraHasKnownFamilyAndSupportedBattery()
    {
        Assert.True(MchoseDeviceCatalog.TryGet(0x5253, 0x1021, out var entry));
        Assert.Equal(MchoseProtocolFamily.K7Ultra, entry.Family);
        Assert.Equal(CapabilityState.Supported,
            entry.Capabilities.Of(DeviceCapability.BatteryRead));
    }
}
