using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 身份/协议缓存按路径失效；路径复用不得把旧型号贴到新设备。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseIdentityCacheTests
{
    [Fact]
    public void PruneRemovesGonePaths()
    {
        var cache = new MchoseIdentityCache();
        cache.SetReported("path-a", new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol("path-a", "keyboard-v3");
        cache.SetModel("path-a", "G87 V3");

        cache.Prune(["path-b"]);

        Assert.False(cache.TryGetReported("path-a", out _));
        Assert.False(cache.TryGetProtocol("path-a", out _));
        Assert.False(cache.TryGetModel("path-a", out _));
    }

    [Fact]
    public void ReusedPathDoesNotInheritOldProtocol()
    {
        var cache = new MchoseIdentityCache();
        cache.SetReported("path", new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol("path", "keyboard-v3");
        cache.Prune(["other"]);

        Assert.False(cache.TryGetProtocol("path", out _));
        cache.SetReported("path", new MchoseReportedIdentity(0x3837, 0x4026));
        Assert.False(cache.TryGetProtocol("path", out _));
    }

    [Fact]
    public void ClearDropsEverything()
    {
        var cache = new MchoseIdentityCache();
        cache.SetReported("path", new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol("path", "keyboard-v3");
        cache.SetModel("path", "G87 V3");
        cache.Clear();

        Assert.False(cache.TryGetReported("path", out _));
        Assert.False(cache.TryGetProtocol("path", out _));
        Assert.False(cache.TryGetModel("path", out _));
    }
}
