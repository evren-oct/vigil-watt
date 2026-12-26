using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Utils;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 接口移除、物理身份重连和重复接口释放的回归测试，不访问硬件。
/// 2026/10/19 21:32:28 kaniu
/// 维护者改动：空扫描不再当"全部拔了"（那是 CM 枚举失败），移除场景改用 other:x 模拟。
/// </summary>
public class PluginReconnectTests : IDisposable
{
    private readonly LogLevel _priorLevel = Log.MinLevel;
    public PluginReconnectTests() => Log.MinLevel = LogLevel.Off;
    public void Dispose() => Log.MinLevel = _priorLevel;

    private static HidDeviceInfo Info(string path, ushort unit = 1, string serial = "")
        => new()
        {
            DevicePath = path,
            Product = "Same controller model",
            Version = unit,
            SerialNumber = serial,
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BreakerCanStopQueriesWithoutInferringOffline(bool requestOffline)
    {
        using var plugin = new FakePlugin { SimulateTimeout = true, RequestOfflineOnTimeout = requestOffline };
        var status = Assert.Single(await plugin.AttachAsync([Info("timeout")], new DeviceClaimRegistry()));
        plugin.Poll(); // 首轮复用探测结果
        plugin.Poll();
        plugin.Poll();
        Assert.False(plugin.BreakerOpen);
        plugin.Poll();
        Assert.True(plugin.BreakerOpen);
        Assert.Equal(!requestOffline, status.IsOnline);
    }

    [Fact]
    public async Task RemovedInterfacePublishesOfflineSnapshotAndReleasesResources()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var initial = Assert.Single(await plugin.AttachAsync([Info("old")], claims));
        var stored = initial.Clone();
        var removed = Assert.Single(await plugin.AttachAsync([Info("other:x")], claims));
        DeviceStatusMerger.Apply(stored, removed);
        Assert.False(stored.IsOnline);
        Assert.Equal(60, stored.BatteryPercent);
        Assert.False(claims.IsClaimedBy("old", plugin.Name));
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
        Assert.Empty(await plugin.AttachAsync([], claims));
    }

    [Fact]
    public async Task ReconnectInSameScanPublishesOfflineThenNewOnlineStatus()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var initial = Assert.Single(await plugin.AttachAsync([Info("old")], claims));
        var updates = await plugin.AttachAsync([Info("new")], claims);
        Assert.Collection(updates,
            offline =>
            {
                Assert.Equal(initial.Id, offline.Id);
                Assert.False(offline.IsOnline);
            },
            replacement =>
            {
                Assert.Equal(initial.Id, replacement.Id);
                Assert.True(replacement.IsOnline);
            });
        var replacement = updates[^1];
        Assert.Equal(initial.Id, replacement.Id);
        Assert.True(replacement.IsOnline);
        Assert.False(claims.IsClaimedBy("old", plugin.Name));
        Assert.True(claims.IsClaimedBy("new", plugin.Name));
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
    }

    [Fact]
    public async Task ReconnectAfterGapUpdatesOneManagerSnapshot()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var manager = new Dictionary<string, DeviceStatus>();
        foreach (var scan in new[] { new[] { Info("old") }, [], new[] { Info("new") } })
            foreach (var update in await plugin.AttachAsync(scan, claims))
            {
                if (!manager.TryGetValue(update.Id, out var stored)) manager[update.Id] = update.Clone();
                else DeviceStatusMerger.Apply(stored, update);
            }
        Assert.True(Assert.Single(manager.Values).IsOnline);
    }

    [Fact]
    public async Task SameReceiverReprobeReturnsOnlyOnlineReplacement()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var initial = Assert.Single(await plugin.AttachAsync([Info("same")], claims));
        plugin.IdentityChanged = true;
        plugin.Poll();
        plugin.Poll();
        var updates = await plugin.AttachAsync([Info("same")], claims);
        var replacement = Assert.Single(updates, status => status.IsOnline);
        Assert.Single(updates, status => !status.IsOnline);
        Assert.Equal(initial.Id, replacement.Id);
        Assert.True(replacement.IsOnline);
        Assert.True(claims.IsClaimedBy("same", plugin.Name));
        Assert.Equal(2, plugin.Streams.Count);
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
    }

    [Fact]
    public async Task EqualNamesWithDifferentPhysicalIdsRemainSeparate()
    {
        using var plugin = new FakePlugin();
        var devices = await plugin.AttachAsync([Info("one", 1), Info("two", 2)], new());
        Assert.Equal(2, devices.Count);
        Assert.Equal(devices[0].Name, devices[1].Name);
        Assert.NotEqual(devices[0].Id, devices[1].Id);
    }

    [Fact]
    public async Task MultipleInterfacesOfSameUnitReleaseDuplicateProbeHandle()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        Assert.Single(await plugin.AttachAsync([Info("one"), Info("alias")], claims));
        Assert.True(claims.IsClaimedBy("one", plugin.Name));
        Assert.False(claims.IsClaimedBy("alias", plugin.Name));
        Assert.True(plugin.Streams[1].SafeFileHandle.IsClosed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedReplacementDoesNotLeaveOldStatusOnlineOrLeakNewHandle(bool identityFailure)
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        await plugin.AttachAsync([Info("old")], claims);
        plugin.FailProbe = !identityFailure;
        plugin.FailIdentity = identityFailure;
        Assert.False(Assert.Single(await plugin.AttachAsync([Info("new")], claims)).IsOnline);
        Assert.False(claims.IsClaimedBy("old", plugin.Name));
        Assert.False(claims.IsClaimedBy("new", plugin.Name));
        foreach (var stream in plugin.Streams)
            Assert.True(stream.SafeFileHandle.IsClosed);
    }

    [Fact]
    public async Task PathCaseChangeDoesNotReopenOrRemoveSameWindowsInterface()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var first = Assert.Single(await plugin.AttachAsync([Info("HID#A")], claims));
        var second = Assert.Single(await plugin.AttachAsync([Info("hid#a")], claims));
        Assert.Same(first, second);
        Assert.Single(plugin.Streams);
        Assert.False(claims.TryClaim("hid#a", "Other"));
        Assert.False(Assert.Single(await plugin.AttachAsync([Info("other:x")], claims)).IsOnline);
        Assert.False(claims.IsClaimedBy("HID#A", plugin.Name));
        Assert.True(claims.TryClaim("hid#a", "Other"));
    }

    [Fact]
    public async Task CaseAliasesInOneScanDoNotOverwriteAndLeakFirstHandle()
    {
        using var plugin = new FakePlugin();
        Assert.Single(await plugin.AttachAsync([Info("HID#A"), Info("hid#a")], new()));
        Assert.Single(plugin.Streams);
    }

    [Fact]
    public async Task DifferentReceiverReusingSamePathCanBeRediscovered()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var original = Assert.Single(await plugin.AttachAsync([Info("same", 1)], claims));
        plugin.IdentityChanged = true;
        plugin.Poll();
        plugin.Poll();
        var result = await plugin.AttachAsync([Info("same", 2)], claims);
        Assert.Single(result, d => d.Id == original.Id && !d.IsOnline);
        Assert.Single(result, d => d.Id != original.Id && d.IsOnline);
        Assert.Equal(2, plugin.Streams.Count);
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
    }

    [Fact]
    public async Task DetectableDeviceReplacementOnSamePathStartsNewSession()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var original = Assert.Single(await plugin.AttachAsync([Info("same", serial: "A")], claims));
        var updates = await plugin.AttachAsync([Info("same", serial: "B")], claims);
        var replacement = Assert.Single(updates, status => status.IsOnline);
        Assert.Single(updates, status => !status.IsOnline);

        Assert.Equal(original.Id, replacement.Id);
        Assert.True(replacement.IsOnline);
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
        Assert.Equal(2, plugin.Streams.Count);
    }

    [Fact]
    public async Task SkippedInterfacePublishesOfflineBeforeSameRoundReplacement()
    {
        using var plugin = new FakePlugin();
        var claims = new DeviceClaimRegistry();
        var original = Assert.Single(await plugin.AttachAsync([Info("old")], claims));
        plugin.SkipOld = true;
        var updates = await plugin.AttachAsync([Info("old"), Info("new")], claims);
        Assert.Collection(updates,
            offline =>
            {
                Assert.Equal(original.Id, offline.Id);
                Assert.False(offline.IsOnline);
            },
            online =>
            {
                Assert.Equal(original.Id, online.Id);
                Assert.True(online.IsOnline);
            });
        Assert.False(claims.IsClaimedBy("old", plugin.Name));
        Assert.True(claims.IsClaimedBy("new", plugin.Name));
        Assert.True(plugin.Streams[0].SafeFileHandle.IsClosed);
    }

    private sealed class FakePlugin : BatteryPluginBase, IDisposable
    {
        public override string Name => "Test";
        public override string DisplayName => "Test";
        public override string DisplayNameEn => "TEST";
        public override DeviceKind Kind => DeviceKind.Gamepad;
        protected override bool ProbeWrites => false;
        protected override bool WritesEnabled => false;
        public List<FileStream> Streams { get; } = [];
        public bool SimulateTimeout { get; set; }
        public bool RequestOfflineOnTimeout { get; set; }
        public bool BreakerOpen { get; private set; }
        private static readonly OfflinePolicy Manual = new() { CountPollFailures = false };
        protected override OfflinePolicy Offline => SimulateTimeout ? Manual : base.Offline;
        public bool FailProbe { get; set; }
        public bool FailIdentity { get; set; }
        public bool IdentityChanged { get; set; }
        public bool SkipOld { get; set; }
        // 只认非 other: 的路径：测试用 other:x 模拟"扫描里有别的 HID 设备、目标设备已消失"，
        // 这样既能走"移除"分支，又不会把空扫描（= CM 枚举失败）当成全拔了。
        protected override bool IsCandidate(HidDeviceInfo info)
            => !info.DevicePath.StartsWith("other:", StringComparison.OrdinalIgnoreCase);
        protected override IReadOnlyCollection<string> SkipPathsForThisPass(
            IReadOnlyList<HidDeviceInfo> availableDevices)
            => SkipOld && availableDevices.Any(info => info.DevicePath == "old")
                ? ["old"] : Array.Empty<string>();
        protected override string BuildDeviceId(HidDeviceInfo info)
            => FailIdentity ? throw new InvalidDataException("Injected identity failure") : $"test:unit-{info.Version}";
        protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
        {
            var stream = new FileStream(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 0, FileOptions.DeleteOnClose);
            Streams.Add(stream);
            return new HidDeviceHandle(info, stream);
        }
        protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
            => FailProbe ? null : ("test", 60, ChargingState.Discharging);
        protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
        {
            if (SimulateTimeout)
            {
                if (RequestOfflineOnTimeout) ReportPollFailure(dev);
                else ReportQueryFailure(dev, requestOffline: false);
                BreakerOpen = dev.WritesDisabled;
            }
            if (IdentityChanged) RequestReprobe(dev);
            return null;
        }
        public void Dispose() => Detach();
    }
}
