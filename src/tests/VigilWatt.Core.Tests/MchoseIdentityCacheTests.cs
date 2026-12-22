using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins.Mchose;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 身份/协议缓存按 HID 会话失效；同路径重开不继承旧型号。
/// 2026/12/13 12:00:00 20211
/// </summary>
public sealed class MchoseIdentityCacheTests
{
    [Fact]
    public void PruneRemovesGoneSessions()
    {
        var cache = new MchoseIdentityCache();
        using var oldHandle = Handle("path-a");
        using var alive = Handle("path-b");
        cache.SetReported(oldHandle, new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol(oldHandle, "keyboard-v3");
        cache.SetModel(oldHandle, "G87 V3");

        cache.Prune([alive.SessionId]);

        Assert.False(cache.TryGetReported(oldHandle, out _));
        Assert.False(cache.TryGetProtocol(oldHandle, out _));
        Assert.False(cache.TryGetModel(oldHandle, out _));
    }

    [Fact]
    public void ReopenedPathDoesNotInheritOldSession()
    {
        var cache = new MchoseIdentityCache();
        using var oldHandle = Handle("path");
        cache.SetReported(oldHandle, new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol(oldHandle, "keyboard-v3");
        oldHandle.Dispose();

        using var reopened = Handle("path");
        Assert.False(cache.TryGetProtocol(reopened, out _));
        cache.SetReported(reopened, new MchoseReportedIdentity(0x3837, 0x4026));
        Assert.False(cache.TryGetProtocol(reopened, out _));
    }

    [Fact]
    public void ClearDropsEverything()
    {
        var cache = new MchoseIdentityCache();
        using var handle = Handle("path");
        cache.SetReported(handle, new MchoseReportedIdentity(0x3837, 0x2029));
        cache.SetProtocol(handle, "keyboard-v3");
        cache.SetModel(handle, "G87 V3");
        cache.Clear();

        Assert.False(cache.TryGetReported(handle, out _));
        Assert.False(cache.TryGetProtocol(handle, out _));
        Assert.False(cache.TryGetModel(handle, out _));
    }

    private static HidDeviceHandle Handle(string path)
        => new(new HidDeviceInfo { DevicePath = path }, new MemoryStream());
}
