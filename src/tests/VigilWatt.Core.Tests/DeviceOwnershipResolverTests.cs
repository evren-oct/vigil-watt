using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Aula;
using VigilWatt.Core.Plugins.Compx;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 已知重叠身份的纯归属裁决与 FA09 单一持有者会话门控。
/// 2026/12/21 21:25:00 20211
/// 覆盖开关、顺序、重复路径、ACK 正确/错误/缺失与 ACK 前电量帧。
/// </summary>
public sealed class DeviceOwnershipResolverTests
{
    private static readonly byte[] AulaAck =
        Convert.FromHexString("130501000a030000000158010000000000000080");

    private static readonly byte[] K98Ack =
        Convert.FromHexString("130501000a03000000021201000000000000003b");

    private static readonly byte[] G75Ack =
        Convert.FromHexString("130501000a030000000115010000000000000000");

    private static readonly byte[] Battery100 =
        Convert.FromHexString("130a01000405640100000000000000000000008c");

    private static readonly byte[] Battery90 =
        Convert.FromHexString("130a010004055a01000000000000000000000082");

    private static HidDeviceInfo Info(
        ushort pid, ushort page = 0xFF02, ushort usage = 0x0002,
        ushort input = 20, ushort output = 20, string? path = null)
        => new()
        {
            DevicePath = path ?? $"test-{Guid.NewGuid():N}",
            VendorId = 0x3554,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = input,
            OutputReportLength = output,
            OutputReportId = 0x13,
            Product = "shared-test",
        };

    [Fact]
    public void VgnExactIdentity_IsUniqueOrDisabledByItsOwnSwitch()
    {
        var info = Info(0xFB56, input: 17, output: 17);
        var on = Resolve([info], Set("Vgn"), EmptyOwners())
            .Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Unique, on.Outcome);
        Assert.Equal("Vgn", on.RoutedPlugin);

        var off = Resolve([info], Set("Pulsar"), EmptyOwners())
            .Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Disabled, off.Outcome);
        Assert.Null(off.RoutedPlugin);
    }

    [Theory]
    [InlineData("Aula", "Aula")]
    [InlineData("Lingbao", "Lingbao")]
    [InlineData("Mchose", "Mchose")]
    [InlineData("Aula,Lingbao", "Aula")]
    [InlineData("Lingbao,Mchose", "Lingbao")]
    [InlineData("Mchose,Aula", "Aula")]
    public void UnconfirmedSharedIdentity_HasOneDeterministicHolder(string enabled, string holder)
    {
        var info = Info(0xFA09);
        var decision = Resolve([info], Set(enabled), EmptyOwners())
            .Decisions.Single();

        Assert.Equal(DeviceOwnershipOutcome.Ambiguous, decision.Outcome);
        Assert.Equal(holder, decision.RoutedPlugin);
        Assert.Null(decision.OwnerPlugin);
    }

    [Fact]
    public void SharedIdentity_OnlyRoutedHolderReceivesInterface()
    {
        var info = Info(0xFA09);
        var snapshot = Resolve([info], Set("Aula,Lingbao,Mchose"), EmptyOwners());

        Assert.Single(snapshot.ForPlugin([info], "Aula"));
        Assert.Empty(snapshot.ForPlugin([info], "Lingbao"));
        Assert.Empty(snapshot.ForPlugin([info], "Mchose"));
    }

    [Fact]
    public void ConfirmedSharedOwner_IsUniqueAndDisabledDoesNotFallBack()
    {
        var info = Info(0xFA09);
        var owners = new Dictionary<string, string> { [CompxSharedIdentity.KeyOf(info)] = "Mchose" };

        var on = Resolve([info], Set("Aula,Mchose"), owners).Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Unique, on.Outcome);
        Assert.Equal("Mchose", on.RoutedPlugin);

        var off = Resolve([info], Set("Aula"), owners).Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Disabled, off.Outcome);
        Assert.Null(off.RoutedPlugin);
    }

    [Fact]
    public void DuplicateCollectionsAndCaseAliases_AreStableAndOtherCollectionsRemainUnknown()
    {
        var shared = Info(0xFA09, path: "HID#SHARED");
        var alias = Info(0xFA09, path: "hid#shared");
        var feature = Info(0xFA09, page: 0xFF04, input: 8, output: 0, path: "feature");
        var snapshot = Resolve(
            [shared, alias, feature], Set("Lingbao"), EmptyOwners());

        Assert.Equal(2, snapshot.Decisions.Count);
        Assert.Equal(DeviceOwnershipOutcome.Ambiguous,
            snapshot.Decisions.Single(d => d.DevicePath == shared.DevicePath).Outcome);
        Assert.Equal(DeviceOwnershipOutcome.Unknown,
            snapshot.Decisions.Single(d => d.DevicePath == feature.DevicePath).Outcome);
        Assert.Single(snapshot.ForPlugin([feature], "Aula"));
    }

    [Fact]
    public void SharedSettingCannotResolveConflictingImplementations()
    {
        var info = Info(0xFA09);
        var first = new DeviceOwnershipCandidate("Aula", "same", OwnershipMatchKind.InterfaceFingerprint)
            { Implementation = "keyboard" };
        var second = first with { Implementation = "headset" };
        foreach (var order in new[] { new[] { first, second }, new[] { second, first } })
        {
            var result = DeviceOwnershipSnapshot.Resolve([info], Set("Aula"), EmptyOwners(),
                new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>> { [info.DevicePath] = order });
            Assert.Equal(DeviceOwnershipOutcome.Ambiguous, Assert.Single(result.Decisions).Outcome);
            Assert.Empty(result.ForPlugin([info], "Aula"));
        }
    }

    [Fact]
    public void GenericCandidate_WorksWithoutCoreBrandBranchAndIgnoresOrder()
    {
        var info = Info(0x2222);
        var first = new DeviceOwnershipCandidate(
            "Simulated", "simulated:exact", OwnershipMatchKind.InterfaceFingerprint);
        var second = new DeviceOwnershipCandidate(
            "Other", "other:exact", OwnershipMatchKind.InterfaceFingerprint);
        var one = DeviceOwnershipSnapshot.Resolve(
            [info], Set("Simulated"), EmptyOwners(),
            new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
            {
                [info.DevicePath] = [first, second],
            }).Decisions.Single();
        var unique = DeviceOwnershipSnapshot.Resolve(
            [info], Set("Simulated"), EmptyOwners(),
            new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
            {
                [info.DevicePath] = [first],
            }).Decisions.Single();
        var reversed = DeviceOwnershipSnapshot.Resolve(
            [info], Set("Simulated"), EmptyOwners(),
            new Dictionary<string, IReadOnlyList<DeviceOwnershipCandidate>>
            {
                [info.DevicePath] = [second, first],
            }).Decisions.Single();

        Assert.Equal(DeviceOwnershipOutcome.Ambiguous, one.Outcome);
        Assert.Equal(one, reversed);
        Assert.Equal(DeviceOwnershipOutcome.Unique, unique.Outcome);
        Assert.Equal("Simulated", unique.RoutedPlugin);
    }

    [Fact]
    public void AulaWrongAckAfterBattery_DoesNotPublishAndRecordsMchose()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, G75Ack);
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);

        Assert.Null(new AulaPlugin().ProbeForTest(handle));
        Assert.Equal("Mchose", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Theory]
    [InlineData("130501000a0300000000a40100000000000000cb", "AULA F99")]
    [InlineData("130501000a030000000158010000000000000080", "AULA F99 Pro")]
    public void AulaModelIsScopedToAcknowledgedHandle(string ack, string expected)
    {
        var info = Info(0xFA09);
        var plugin = new AulaPlugin();
        using var stream = new DuplexStream(Convert.FromHexString(ack), Battery90);
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);
        Assert.Equal(90, plugin.ProbeForTest(handle)?.Percent);
        Assert.Equal(expected, plugin.SessionModel(handle));
        using var other = new HidDeviceHandle(info, new MemoryStream());
        Assert.Null(plugin.SessionModel(other));
    }

    [Fact]
    public void AulaBatteryBeforeAck_IsIgnoredUntilFreshFrameAfterAck()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, AulaAck, Battery90);
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);

        var result = new AulaPlugin().ProbeForTest(handle);

        Assert.Equal(90, result?.Percent);
        Assert.Equal("Aula", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Fact]
    public void MchoseCorrectAckThenBattery_PublishesOnlyAfterIdentity()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, G75Ack, Battery90);
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);

        (string Protocol, int? Percent, ChargingState Charging)? result = null;
        WithMchoseEnabled(() => result = new MchosePlugin().ProbeForTest(handle));

        Assert.Equal(90, result?.Percent);
        Assert.Equal("Mchose", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Fact]
    public void MchoseWrongAckAfterBattery_ReturnsWithoutPublishing()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, AulaAck);
        using var handle = new HidDeviceHandle(info, stream);
        handle.Authorize(_ => true);

        WithMchoseEnabled(() => Assert.Null(new MchosePlugin().ProbeForTest(handle)));
        Assert.Equal("Aula", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Fact]
    public void K98AckClassifiesAsLingbao()
    {
        Assert.True(CompxSessionAck.TryGetModelCode(K98Ack, out ushort model));
        Assert.Equal(CompxSharedBrand.Lingbao, CompxSharedIdentity.Classify(model));
    }

    private static HashSet<string> Set(string csv)
        => csv.Split(',').Select(x => x.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, string> EmptyOwners() => new(StringComparer.OrdinalIgnoreCase);

    private static DeviceOwnershipSnapshot Resolve(
        IReadOnlyList<HidDeviceInfo> devices,
        IReadOnlySet<string> enabled,
        IReadOnlyDictionary<string, string> owners)
    {
        var candidates = devices
            .GroupBy(device => device.DevicePath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
            group => group.Key,
            group => Candidates(group.First()),
            StringComparer.OrdinalIgnoreCase);
        return DeviceOwnershipSnapshot.Resolve(devices, enabled, owners, candidates);
    }

    private static IReadOnlyList<DeviceOwnershipCandidate> Candidates(HidDeviceInfo info)
    {
        if (info.VendorId == 0x3554 && info.ProductId is 0xFB56 or 0xFB57)
            return [new("Vgn", $"vgn:{info.DevicePath}", OwnershipMatchKind.InterfaceFingerprint)];
        if (info.VendorId != 0x3554 || info.ProductId != 0xFA09
            || info.UsagePage != 0xFF02 || info.Usage != 0x0002)
            return [];
        return
        [
            new("Aula", CompxSharedIdentity.KeyOf(info), OwnershipMatchKind.SharedSession,
                "compx-shared", 0),
            new("Lingbao", CompxSharedIdentity.KeyOf(info), OwnershipMatchKind.SharedSession,
                "compx-shared", 1),
            new("Mchose", CompxSharedIdentity.KeyOf(info), OwnershipMatchKind.SharedSession,
                "compx-shared", 2),
        ];
    }

    [Theory]
    [InlineData(0x41E4, 0x2001)]
    [InlineData(0x3837, 0x201B)]
    public void VerifiedV1SessionUsesRealLedgerAndReadsBattery(int vid, int pid)
    {
        var info = new HidDeviceInfo
        {
            DevicePath = Guid.NewGuid().ToString("N"), VendorId = (ushort)vid, ProductId = (ushort)pid,
            UsagePage = 0xFF02, Usage = 2, InputReportLength = 20, OutputReportLength = 20, OutputReportId = 0x13,
        };
        using var stream = new DuplexStream(Battery90);
        using var handle = new HidDeviceHandle(info, stream);
        WithMchoseEnabled(() =>
        {
            var result = new MchosePlugin().ProbeForTest(handle);
            Assert.Equal(90, result?.Percent);
            Assert.Equal(MchoseV1Codec.BuildFrame(MchoseV1Codec.SessionCmd, 1), Assert.Single(stream.Writes));
            Assert.False(handle.IsOperationAllowed(ActiveOperation.DpiRead));
            Assert.False(handle.IsOperationAllowed(ActiveOperation.RateRead));
        });
    }

    [Fact]
    public async Task FailedHolderReleasesClaimAndRoutesNextHandshakeWithoutSharingAuthorization()
    {
        var info = Info(0xFA09);
        var claims = new DeviceClaimRegistry();
        using var stream = new DuplexStream(Battery100, G75Ack);
        var holder = new FakeAulaHolder(stream);
        Assert.Empty(await holder.AttachAsync([info], claims));
        Assert.Null(claims.OwnerOf(info.DevicePath));
        Assert.Single(stream.Writes);
        var key = CompxSharedIdentity.KeyOf(info);
        Assert.False(CompxSharedIdentity.Snapshot().ContainsKey(key));
        var routes = CompxSharedIdentity.RoutingSnapshot();
        Assert.Equal("Mchose", Resolve([info], Set("Aula,Mchose"), routes).Decisions.Single().RoutedPlugin);
        Assert.Null(Resolve([info], Set("Aula"), routes).Decisions.Single().RoutedPlugin);
        CompxSharedIdentity.BeginProbe(info, "Mchose");
        Assert.False(CompxSharedIdentity.RoutingSnapshot().ContainsKey(key));
        using var missingAck = new DuplexStream(Battery90);
        using var next = new HidDeviceHandle(info, missingAck);
        WithMchoseEnabled(() => Assert.Null(new MchosePlugin().ProbeForTest(next)));
        Assert.Single(missingAck.Writes);
        Assert.False(CompxSharedIdentity.Snapshot().ContainsKey(key));
    }

    private sealed class FakeAulaHolder(Stream stream) : BatteryPluginBase
    {
        public override string Name => "Aula";
        public override string DisplayName => "测试";
        public override string DisplayNameEn => "Test";
        public override DeviceKind Kind => DeviceKind.Keyboard;
        protected override bool WritesEnabled => true;
        protected override bool IsCandidate(HidDeviceInfo info) => CompxSharedIdentity.IsSharedFingerprint(info);
        protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
            => operation == ActiveOperation.IdentityQuery;
        protected override HidDeviceHandle OpenDevice(HidDeviceInfo info) => new(info, stream);
        protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
            => new AulaPlugin().ProbeForTest(handle);
        protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;
    }

    private static void WithMchoseEnabled(Action action)
    {
        var settings = AppSettings.Load();
        settings.PluginEnabled.TryGetValue("Mchose", out bool previous);
        settings.PluginEnabled["Mchose"] = true;
        try
        {
            action();
        }
        finally
        {
            settings.PluginEnabled["Mchose"] = previous;
        }
    }

    private sealed class DuplexStream : Stream
    {
        private readonly Queue<byte[]> _frames;
        private byte[]? _current;
        private int _offset;

        public DuplexStream(params byte[][] frames)
            => _frames = new Queue<byte[]>(frames.Select(frame => (byte[])frame.Clone()));

        public List<byte[]> Writes { get; } = [];
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_current is null || _offset >= _current.Length)
            {
                if (_frames.Count == 0) return 0;
                _current = _frames.Dequeue();
                _offset = 0;
            }
            int n = Math.Min(count, _current.Length - _offset);
            Array.Copy(_current, _offset, buffer, offset, n);
            _offset += n;
            return n;
        }

        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromResult(Read(buffer, offset, count));

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(ReadInto(buffer.Span));

        private int ReadInto(Span<byte> buffer)
        {
            var temp = new byte[buffer.Length];
            int n = Read(temp, 0, temp.Length);
            temp.AsSpan(0, n).CopyTo(buffer);
            return n;
        }

        public override void Write(byte[] buffer, int offset, int count)
            => Writes.Add(buffer.AsSpan(offset, count).ToArray());

        public override Task WriteAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Writes.Add(buffer.ToArray());
            return ValueTask.CompletedTask;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
