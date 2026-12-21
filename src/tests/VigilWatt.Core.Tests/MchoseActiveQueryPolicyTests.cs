using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 迈从主动查询白名单——只有能力为 supported 的已解析接口才允许发查询帧。
/// 2026/12/13 12:00:00 20211
/// Pending 只放行身份查询，见 docs/hardware/safety.md §3。
/// </summary>
public sealed class MchoseActiveQueryPolicyTests
{
    [Fact]
    public void VerifiedKeyboardV1_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x41E4, 0x2001, 0xFF02, 0x0002, 20, 20, 0, 0x13), "keyboard-v1"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x201B, 0xFF02, 0x0002, 20, 20, 0, 0x13), "keyboard-v1"));
        var shared = Info(0x3554, 0xFA09, 0xFF02, 0x0002, 20, 20, 0, 0x13);
        Assert.False(MchoseActiveQueryPolicy.Allows(shared, "keyboard-v1"));
        Assert.True(MchoseActiveQueryPolicy.AllowsSharedIdentityProbe(
            MchoseIdentityResolver.Default.Resolve(shared)));
    }

    [Fact]
    public void VerifiedCzAndV2_RemainAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x3033, 0xFF31, 0x0074, 65, 65, 0, 0x00), "cz-block"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x100A, 0xFF00, 0x0002, 65, 65, 0, 0x11), "mouse-v2"));
    }

    [Fact]
    public void VerifiedGmouseAndHeadsets_RemainAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4245, 0xFF01, 0x0010, 65, 65, 0, 0x00), "gmouse"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x291D, 0x385D, 0xFF90, 0x0001, 64, 64, 0, 0x55), "headset-v9"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x6045, 0xFF90, 0x0001, 64, 64, 0, 0x55), "headset-x9"));
    }

    [Fact]
    public void VerifiedK7Ultra_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x1001, 0xFF01, 0x0001, 0, 0, 21, 0x11), "mchose-k7-ultra"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x5253, 0x1021, 0xFF0B, 0x00C4, 0, 0, 21, 0x11), "mchose-k7-ultra"));
    }

    [Fact]
    public void SharedDongleAllowsIdentityQueryButNotBatteryQuery()
    {
        var info = Info(0x3837, 0x1018, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        Assert.False(MchoseActiveQueryPolicy.Allows(info, "mchose-0x4d"));
        Assert.True(MchoseActiveQueryPolicy.AllowsIdentityQuery(info));
    }

    [Fact]
    public void VerifiedKeyboardV3_RemainsAllowed()
    {
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2029, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
        Assert.True(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2025, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
    }

    [Fact]
    public void UnknownAndCandidateIdentities_AreDenied()
    {
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4099, 0xFF00, 0x0002, 64, 64, 0, 0x4D), "mouse-v2"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x5253, 0x1020, 0xFF01, 0x0001, 0, 0, 21, 0x11), "mchose-k7-ultra"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x2023, 0xFF80, 0x0001, 64, 64, 0, 0x4D), "keyboard-v3"));
    }

    [Fact]
    public void UnverifiedRuntimeEntries_AreDenied()
    {
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x1014, 0xFF01, 0x0001, 64, 64, 0, 0x4D), "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x4028, 0xFF01, 0x0001, 64, 64, 0, 0x4D), "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(
            Info(0x3837, 0x100C, 0xFF01, 0x0001, 0, 0, 21, 0x00), "mouse-a5"));
    }

    [Fact]
    public void ProtocolMismatch_IsDenied()
    {
        var cz = Info(0x3837, 0x3033, 0xFF31, 0x0074, 65, 65, 0, 0x00);
        Assert.False(MchoseActiveQueryPolicy.Allows(cz, "mchose-0x4d"));
        Assert.False(MchoseActiveQueryPolicy.Allows(cz, "mouse-v2"));
    }

    [Fact]
    public void DpiAndRate_RequireIndependentOperations()
    {
        var baseline = MchoseIdentityResolver.Default.Resolve(
            Info(0x3837, 0x4026, 0xFF01, 0x0001, 64, 64, 0, 0x4D));
        var dpiOnly = baseline with
        {
            State = MchoseResolutionState.ExactModel,
            Protocol = "mchose-0x4d",
            ActiveOperations = new HashSet<ActiveOperation> { ActiveOperation.DpiRead },
        };

        Assert.True(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.DpiRead));
        Assert.False(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.RateRead));
        Assert.False(MchoseActiveQueryPolicy.Allows(dpiOnly, "mchose-0x4d", ActiveOperation.BatteryRead));
    }

    [Fact]
    public void Verified0x4DBatteryOnly_DoesNotSendPointerQueries()
    {
        var info = Info(0x3837, 0x4026, 0xFF01, 0x0001, 64, 64, 0, 0x4D);
        using var stream = new MemoryStream();
        using var handle = new HidDeviceHandle(info, stream);

        new MchosePlugin().ReadPointerForTest(handle);

        Assert.Equal(0, stream.Length);
    }

    private static HidDeviceInfo Info(
        ushort vid, ushort pid, ushort page, ushort usage,
        ushort input, ushort output, ushort feature, byte reportId, string? product = null)
        => new()
        {
            DevicePath = $"\\\\?\\hid#vid_{vid:x4}&pid_{pid:x4}&mi_00&col05#test-{page:X4}-{usage:X4}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = input,
            OutputReportLength = output,
            FeatureReportLength = feature,
            OutputReportId = reportId,
            Product = product ?? "",
        };
}
