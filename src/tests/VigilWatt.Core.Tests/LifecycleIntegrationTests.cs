using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 用内存句柄验证路由淘汰、迟到状态和撤销授权后的重新授权生命周期。
/// 2026/12/23 21:55:12 20211
/// </summary>
public sealed class LifecycleIntegrationTests
{
    private static HidDeviceInfo Info(string path) => new()
    {
        DevicePath = path,
        VendorId = 0x1234,
        ProductId = 0x5678,
        UsagePage = 0xFF00,
        Usage = 1,
        InputReportLength = 8,
        OutputReportLength = 8,
        Product = "Lifecycle test device",
    };

    [Fact]
    public async Task RouteEvictionPublishesOfflineAndReleasesTheOldSession()
    {
        using var plugin = new LifecyclePlugin();
        var claims = new DeviceClaimRegistry();
        var old = Info("route-old");
        var witness = Info("witness");
        var initial = Assert.Single(await plugin.AttachAsync([old], claims));
        Assert.True(initial.IsOnline);

        var ownership = DeviceOwnershipSnapshot.Resolve(
            [old, witness],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Other" },
            new Dictionary<string, string>(),
            new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
            {
                [old.DevicePath] =
                    [new DeviceOwnershipCandidate("Other", "other-key", OwnershipMatchKind.InterfaceFingerprint)],
            });
        var routed = ownership.ForPlugin([old, witness], plugin.Name);
        Assert.Equal(witness.DevicePath, Assert.Single(routed).DevicePath);

        var removed = Assert.Single(await plugin.AttachAsync(routed, claims, reconcile: false));

        Assert.Equal(initial.Id, removed.Id);
        Assert.False(removed.IsOnline);
        Assert.False(claims.IsClaimedBy(old.DevicePath, plugin.Name));
        Assert.True(Assert.Single(plugin.Handles).IsDisposed);
    }

    [Fact]
    public async Task ReleasedSessionWithoutReplacementDropsLateStatus()
    {
        using var plugin = new LifecyclePlugin();
        var claims = new DeviceClaimRegistry();
        var old = Info("route-old");
        var witness = Info("witness");
        var initial = Assert.Single(await plugin.AttachAsync([old], claims));
        var pushed = new List<DeviceStatus>();
        plugin.StatusPushed += pushed.Add;

        var removed = Assert.Single(await plugin.AttachAsync([witness], claims, reconcile: false));
        Assert.False(removed.IsOnline);
        Assert.Equal(initial.SessionId, removed.SessionId);
        Assert.Single(plugin.Handles);
        Assert.Empty(pushed);

        removed.IsOnline = true;
        removed.BatteryPercent = 99;
        plugin.Push(removed);

        Assert.Empty(pushed);
    }

    [Fact]
    public async Task RevokeWritesBlocksUntilTheNextAttachReauthorizes()
    {
        using var plugin = new LifecyclePlugin();
        var claims = new DeviceClaimRegistry();
        var info = Info("owned");
        var status = Assert.Single(await plugin.AttachAsync([info], claims));
        var handle = Assert.Single(plugin.Handles);
        var stream = Assert.Single(plugin.Streams);
        var report = new byte[] { 0x01 };

        Assert.True(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
        plugin.RevokeWrites();
        Assert.False(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
        Assert.False(handle.WriteOutput(report, TimeSpan.Zero, ActiveOperation.BatteryRead));
        Assert.Equal(0L, stream.Length);

        var reattached = Assert.Single(await plugin.AttachAsync([info], claims));

        Assert.Same(status, reattached);
        Assert.Single(plugin.Handles);
        Assert.True(handle.IsOperationAllowed(ActiveOperation.BatteryRead));
        Assert.True(handle.WriteOutput(report, TimeSpan.Zero, ActiveOperation.BatteryRead));
        Assert.Equal((long)report.Length, stream.Length);
    }

    private sealed class LifecyclePlugin : BatteryPluginBase, IDisposable
    {
        public override string Name => "Test";
        public override string DisplayName => "Test";
        public override string DisplayNameEn => "TEST";
        public override DeviceKind Kind => DeviceKind.Mouse;
        protected override bool ProbeWrites => false;
        protected override bool WritesEnabled => true;
        protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
            => operation == ActiveOperation.BatteryRead;

        public List<HidDeviceHandle> Handles { get; } = [];
        public List<MemoryStream> Streams { get; } = [];

        protected override bool IsCandidate(HidDeviceInfo info)
            => info.DevicePath == "route-old" || info.DevicePath == "owned";

        protected override string BuildDeviceId(HidDeviceInfo info) => $"test:{info.DevicePath}";

        protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
        {
            var stream = new MemoryStream();
            Streams.Add(stream);
            var handle = new HidDeviceHandle(info, stream);
            Handles.Add(handle);
            return handle;
        }

        protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
            => ("test", 60, ChargingState.Discharging);

        protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

        public void Push(DeviceStatus status) => RaiseStatusPushed(status);

        public void Dispose() => Detach();
    }
}
