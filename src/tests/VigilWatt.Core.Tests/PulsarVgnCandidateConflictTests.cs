using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Pulsar;
using VigilWatt.Core.Plugins.Vgn;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： Pulsar 宽候选不得越过 VGN y2 的明确身份，正确品牌关闭时也不回退。
/// 2026/12/21 21:05:00 20211
/// 冲突背景与验收边界见 docs/hardware/brands/pulsar.md 与 vgn.md。
/// </summary>
public sealed class PulsarVgnCandidateConflictTests
{
    private static HidDeviceInfo Info(
        ushort pid, ushort vid = 0x3554, ushort page = 0xFF02, ushort usage = 0x0002,
        ushort inputLength = 17, ushort outputLength = 17, string path = "test")
        => new()
        {
            DevicePath = $"{path}-{vid:X4}-{pid:X4}-{page:X4}-{usage:X4}-{inputLength}-{outputLength}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = inputLength,
            OutputReportLength = outputLength,
        };

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void VgnIdentity_NeverFallsBackToPulsar(bool pulsarEnabled, bool vgnEnabled)
    {
        var info = Info(0xFB56);
        var pulsar = new PulsarPlugin();
        var vgn = new VgnPlugin();

        var enabled = new HashSet<string>();
        if (pulsarEnabled) enabled.Add(pulsar.Name);
        if (vgnEnabled) enabled.Add(vgn.Name);
        var candidates = new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
        {
            [info.DevicePath] = pulsar.GetOwnershipCandidates(info)
                .Concat(vgn.GetOwnershipCandidates(info)).ToArray(),
        };
        var routes = DeviceOwnershipSnapshot.Resolve([info], enabled,
            new Dictionary<string, string>(), candidates);
        Assert.Empty(routes.ForPlugin([info], pulsar.Name));
        Assert.Equal(vgnEnabled ? 1 : 0, routes.ForPlugin([info], vgn.Name).Count);
        Assert.Equal(vgnEnabled ? DeviceOwnershipOutcome.Unique : DeviceOwnershipOutcome.Disabled,
            routes.Decisions.Single().Outcome);
    }

    [Theory]
    [InlineData(0xFB56)]
    [InlineData(0xFB57)]
    public void BothConfirmedVgnPids_AreExcludedFromPulsar(ushort pid)
    {
        var info = Info(pid);
        Assert.True(new VgnPlugin().IsCandidateForTest(info));
        Assert.False(new PulsarPlugin().IsCandidateForTest(info));
    }

    [Fact]
    public async Task DisabledVgn_LeavesRejectedTargetUnclaimed()
    {
        var info = Info(0xFB56);
        var claims = new DeviceClaimRegistry();

        var result = await new PulsarPlugin().AttachAsync([info], claims);

        Assert.Empty(result);
        Assert.Null(claims.OwnerOf(info.DevicePath));
    }

    [Fact]
    public void DuplicateAndConcurrentCandidateChecks_AreStable()
    {
        var pulsar = new PulsarPlugin();
        var variants = new[]
        {
            Info(0xFB56, path: "a"),
            Info(0xFB56, path: "A"),
            Info(0xFB56, path: "b"),
            Info(0xFB57, path: "c"),
        };

        Parallel.ForEach(variants.Concat(variants), info =>
            Assert.False(pulsar.IsCandidateForTest(info)));
    }

    [Theory]
    [InlineData(0xF508, 0xFF02, 0x0001)]
    [InlineData(0xF508, 0x0001, 0xFF02)]
    public void NonConflictingPulsarInterface_RemainsEligible(ushort pid, ushort page, ushort usage)
        => Assert.True(new PulsarPlugin().IsCandidateForTest(Info(pid, page: page, usage: usage)));

    [Fact]
    public void OnlyConfirmedPulsarCanQuery()
    {
        var plugin = new PulsarPlugin();
        Assert.True(plugin.AllowsQuery(Info(0xF508)));
        Assert.False(plugin.AllowsQuery(Info(0xFA09)));
        Assert.False(plugin.AllowsQuery(Info(0xFFFF)));
    }

    [Fact]
    public void SharedFa09Identity_IsNotHardAssignedInThisFix()
        => Assert.True(new PulsarPlugin().IsCandidateForTest(Info(0xFA09)));

    [Fact]
    public void VgnFeatureCollection_RemainsOutsidePulsar()
    {
        var feature = Info(0xFB56, page: 0xFF04);
        Assert.False(new VgnPlugin().IsCandidateForTest(feature));
        Assert.False(new PulsarPlugin().IsCandidateForTest(feature));
    }
}
