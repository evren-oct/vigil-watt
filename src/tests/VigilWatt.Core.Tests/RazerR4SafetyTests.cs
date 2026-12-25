using VigilWatt.Core.Devices;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证雷蛇路径阻断、限频、首次发现重试和充电独立发布的生产链边界。
/// 2026/12/23 18:00:00 agent
/// </summary>
public sealed class RazerR4SafetyTests
{
    private static HidDeviceInfo Info(ushort pid, string path, ushort page = 0xFF00,
        ushort usage = 1, ushort feature = 0, byte id = 2) => new()
    {
        VendorId = 0x1532,
        ProductId = pid,
        UsagePage = page,
        Usage = usage,
        FeatureReportLength = feature,
        InputReportLength = feature == 0 ? (ushort)64 : (ushort)0,
        OutputReportLength = feature == 0 ? (ushort)64 : (ushort)0,
        OutputReportId = id,
        DevicePath = path,
    };

    private static HidDeviceInfo Pa(string path = "hid&mi_03&col02#pa") =>
        Info(0x0555, path, usage: 1, id: 2);

    private static HidDeviceInfo V3(ushort pid, string path) =>
        Info(pid, path, 0xFF14, 1, id: 2);

    [Fact]
    public async Task ReleaseFailureSurvivesFilteringReopenEmptyAndNewHandle()
    {
        var time = new ManualTimeProvider();
        var port = new ScriptedPort { BlockRelease = true };
        var plugin = new TestRazerPlugin(true, time, port);
        var claims = new DeviceClaimRegistry();
        var device = Pa();

        Assert.Empty(await plugin.AttachAsync([device], claims));
        int failedSends = port.SendCount;
        Assert.True(failedSends > 0);

        Assert.Contains(device.DevicePath, plugin.SkipsForTest([Pa("other:path")]));
        Assert.Contains(device.DevicePath, plugin.SkipsForTest([device, Pa("other:path")]));
        Assert.Empty(await plugin.AttachAsync([Pa("other:path")], claims));
        Assert.Equal(failedSends, port.SendCount);
        var ownership = DeviceOwnershipSnapshot.Resolve(
            [device],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Other" },
            new Dictionary<string, string>(),
            new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
            {
                [device.DevicePath] =
                    [new("Other", "other-key", OwnershipMatchKind.InterfaceFingerprint)],
            });
        var routed = ownership.ForPlugin([device], plugin.Name);
        Assert.Empty(routed);
        Assert.Empty(await plugin.AttachAsync(routed, claims, reconcile: false));
        Assert.Equal(failedSends, port.SendCount);

        plugin.Detach();
        Assert.Empty(await plugin.AttachAsync([device], claims));
        Assert.Equal(failedSends, port.SendCount);

        plugin.ObserveFullEnumeration([], isComplete: true);
        plugin.ObserveFullEnumeration([device.DevicePath], isComplete: false);
        Assert.Empty(await plugin.AttachAsync([device], claims));
        Assert.Equal(failedSends, port.SendCount);

        port.BlockRelease = false;
        port.RespondToQueries = true;
        plugin.ObserveFullEnumeration([Pa("other:path").DevicePath], isComplete: true);
        var reinserted = Assert.Single(await plugin.AttachAsync([device], claims));
        Assert.True(reinserted.IsOnline);
        Assert.True(port.SendCount > failedSends);
    }

    [Fact]
    public async Task KnownCandidateSurvivesBackgroundFilterAndRetriesAfterWake()
    {
        var time = new ManualTimeProvider();
        var port = new ScriptedPort();
        var plugin = new TestRazerPlugin(true, time, port);
        var known = Pa("hid&mi_03&col02#sleeping");
        var unknown = Info(0x0095, "hid&pid_0095#unknown", page: 1, usage: 2);
        var knownPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in new[] { known, unknown })
        {
            if (plugin.IsKnownMatchCandidate(info)) knownPaths.Add(info.DevicePath);
        }
        var match = RegisteredHidFilter.Filter([known, unknown], new HashSet<string>(), knownPaths);
        Assert.Single(match, known);

        var claims = new DeviceClaimRegistry();
        Assert.Empty(await plugin.AttachAsync(match, claims));
        port.RespondToQueries = true;
        var awake = Assert.Single(await plugin.AttachAsync(match, claims));
        Assert.True(awake.IsOnline);
        Assert.Equal(2, plugin.OpenCount);
    }

    [Fact]
    public void V3RateLimitSurvivesPathsReopenAndScanningButStaysFamilyScoped()
    {
        var time = new ManualTimeProvider();
        var plugin = new TestRazerPlugin(false, time, new ScriptedPort());
        var receiver = V3(0x0577, "hid&mi_05&pid_0577#receiver");
        var moved = V3(0x0577, "hid&mi_05&pid_0577#other-port");
        var cable = V3(0x0576, "hid&mi_05&pid_0576#cable");
        var otherFamily = V3(0x0579, "hid&mi_05&pid_0579#pro");

        Assert.True(plugin.BeginForTest(receiver));
        Assert.False(plugin.BeginForTest(receiver));
        Assert.False(plugin.BeginForTest(moved));
        Assert.False(plugin.BeginForTest(cable));
        Assert.True(plugin.BeginForTest(otherFamily));

        plugin.Detach();
        _ = plugin.SkipsForTest([moved, otherFamily]);
        plugin.ObserveFullEnumeration([receiver.DevicePath, moved.DevicePath, cable.DevicePath], true);
        Assert.False(plugin.BeginForTest(moved));

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.True(plugin.BeginForTest(moved));
        Assert.False(plugin.BeginForTest(cable));
    }

    [Fact]
    public async Task ChargingPollDoesNotRepublishCachedBattery()
    {
        var time = new ManualTimeProvider();
        var port = new ScriptedPort { RespondToQueries = true };
        var plugin = new TestRazerPlugin(true, time, port);
        var claims = new DeviceClaimRegistry();
        var status = Assert.Single(await plugin.AttachAsync([Pa()], claims));
        Assert.Equal(79, status.BatteryPercent);
        Assert.Equal(ChargingState.Unknown, status.Charging);

        Assert.Empty(plugin.Poll());
        port.Frames.Clear();
        var updated = Assert.Single(plugin.Poll());
        Assert.Equal(79, updated.BatteryPercent);
        Assert.Equal(ChargingState.Discharging, updated.Charging);
        Assert.Equal(0x2A, Assert.Single(port.Frames, frame => frame[10] is 0x21 or 0x2A)[10]);
    }

    private sealed class TestRazerPlugin(
        bool fast,
        TimeProvider time,
        ScriptedPort port) : RazerPluginBase(time)
    {
        public override DeviceKind Kind => DeviceKind.Headset;
        protected override bool FastGroup => fast;
        protected override bool WritesEnabled => true;
        protected override TimeSpan ResolveProbeCooldown(HidDeviceInfo info) => TimeSpan.Zero;
        public int OpenCount { get; private set; }
        private protected override IRazerPort CreatePort(HidDeviceHandle handle) => port;
        protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
        {
            OpenCount++;
            return new HidDeviceHandle(info, new MemoryStream());
        }
    }

    private sealed class ScriptedPort : IRazerPort
    {
        public bool BlockRelease { get; set; }
        public bool RespondToQueries { get; set; }
        public int SendCount { get; private set; }
        public List<byte[]> Frames { get; } = [];
        private readonly Queue<byte[]?> _replies = new();

        public bool Allows(ActiveOperation operation) => true;
        public HidWriteOutcome Feature(byte reportId, byte[] payload, ActiveOperation operation)
            => Submit(payload);
        public HidWriteOutcome Output(byte[] report, TimeSpan timeout, ActiveOperation operation)
            => Submit(report);
        public byte[]? GetFeature(byte reportId, ActiveOperation operation) => Read();
        public byte[]? ReadInput(TimeSpan timeout) => Read();

        private HidWriteOutcome Submit(byte[] frame)
        {
            SendCount++;
            Frames.Add(frame.ToArray());
            if (BlockRelease && frame.Length > 11 && frame[10] == 0xE1 && frame[11] == 0)
                return HidWriteOutcome.InFlightUnknown;
            if (RespondToQueries && frame.Length > 10)
            {
                if (frame[10] == 0x21) _replies.Enqueue(RazerHeadsetCodecTests.Battery());
                if (frame[10] == 0x2A) _replies.Enqueue(RazerHeadsetCodecTests.Charging());
            }
            return HidWriteOutcome.Completed;
        }

        private byte[]? Read() => _replies.Count > 0 ? _replies.Dequeue() : null;
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(_milliseconds);
        public void Advance(TimeSpan duration) => _milliseconds += (long)duration.TotalMilliseconds;
    }
}
