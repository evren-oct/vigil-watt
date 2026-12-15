using VigorWatt = VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Hid;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 共享 dongle 不得单独产生型号；0x1015 + 自报 PID 才出 G87/G98/K87 V3。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseSharedDongleTests
{
    [Fact]
    public void SharedKeyboardDongleAloneIsPending()
    {
        var resolution = VigorWatt.MchoseIdentityResolver.Default.Resolve(Info(0x1015));
        Assert.Equal(VigorWatt.MchoseResolutionState.Pending, resolution.State);
        Assert.Empty(resolution.Model);
        Assert.Equal("keyboard-v3", resolution.Protocol);
    }

    [Theory]
    [InlineData(0x2029, "G87 V3", false)]
    [InlineData(0x2025, "G98 V3", false)]
    [InlineData(0x2023, "K87 V3", true)]
    public void SharedKeyboardDongleUsesReportedIdentity(ushort pid, string model, bool candidate)
    {
        var resolution = VigorWatt.MchoseIdentityResolver.Default.Resolve(
            Info(0x1015), new VigorWatt.MchoseReportedIdentity(0x3837, pid));
        Assert.Equal(VigorWatt.MchoseResolutionState.ReportedModel, resolution.State);
        Assert.Equal(model, resolution.Model);
        Assert.True(resolution.Claimable);
        Assert.Equal(candidate, resolution.IsCandidate);
    }

    [Fact]
    public void UnknownReportedPidIsUnresolved()
    {
        var resolution = VigorWatt.MchoseIdentityResolver.Default.Resolve(
            Info(0x1015), new VigorWatt.MchoseReportedIdentity(0x3837, 0x9999));
        Assert.Equal(VigorWatt.MchoseResolutionState.ReportedUnresolved, resolution.State);
        Assert.Empty(resolution.Model);
        Assert.False(resolution.AllowsCapabilityQuery);
    }

    [Fact]
    public void ReportedModelOutsideSharedByIsUnresolved()
    {
        var resolution = VigorWatt.MchoseIdentityResolver.Default.Resolve(
            Info(0x1015), new VigorWatt.MchoseReportedIdentity(0x3837, 0x4026));
        Assert.Equal(VigorWatt.MchoseResolutionState.ReportedUnresolved, resolution.State);
        Assert.Empty(resolution.Model);
        Assert.False(resolution.AllowsCapabilityQuery);
    }

    [Fact]
    public void UnconfirmedAliasIsNotRuntime()
    {
        var resolution = VigorWatt.MchoseIdentityResolver.Default.Resolve(Info(0x1017));
        Assert.Equal(VigorWatt.MchoseResolutionState.Unknown, resolution.State);
    }

    private static HidDeviceInfo Info(ushort pid)
        => new()
        {
            DevicePath = $"test-3837-{pid:X4}",
            VendorId = 0x3837,
            ProductId = pid,
            UsagePage = 0xFF80,
            Usage = 0x0001,
            InputReportLength = 64,
            OutputReportLength = 64,
            FeatureReportLength = 0,
            OutputReportId = 0x4D,
        };
}
