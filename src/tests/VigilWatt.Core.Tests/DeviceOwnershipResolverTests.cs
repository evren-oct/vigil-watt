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
        var on = DeviceOwnershipSnapshot.Resolve([info], Set("Vgn"), EmptyOwners())
            .Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Unique, on.Outcome);
        Assert.Equal("Vgn", on.RoutedPlugin);

        var off = DeviceOwnershipSnapshot.Resolve([info], Set("Pulsar"), EmptyOwners())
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
        var decision = DeviceOwnershipSnapshot.Resolve([info], Set(enabled), EmptyOwners())
            .Decisions.Single();

        Assert.Equal(DeviceOwnershipOutcome.Ambiguous, decision.Outcome);
        Assert.Equal(holder, decision.RoutedPlugin);
        Assert.Null(decision.OwnerPlugin);
    }

    [Fact]
    public void SharedIdentity_OnlyRoutedHolderReceivesInterface()
    {
        var info = Info(0xFA09);
        var snapshot = DeviceOwnershipSnapshot.Resolve([info], Set("Aula,Lingbao,Mchose"), EmptyOwners());

        Assert.Single(snapshot.ForPlugin([info], "Aula"));
        Assert.Empty(snapshot.ForPlugin([info], "Lingbao"));
        Assert.Empty(snapshot.ForPlugin([info], "Mchose"));
    }

    [Fact]
    public void ConfirmedSharedOwner_IsUniqueAndDisabledDoesNotFallBack()
    {
        var info = Info(0xFA09);
        var owners = new Dictionary<string, string> { [CompxSharedIdentity.KeyOf(info)] = "Mchose" };

        var on = DeviceOwnershipSnapshot.Resolve([info], Set("Aula,Mchose"), owners).Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Unique, on.Outcome);
        Assert.Equal("Mchose", on.RoutedPlugin);

        var off = DeviceOwnershipSnapshot.Resolve([info], Set("Aula"), owners).Decisions.Single();
        Assert.Equal(DeviceOwnershipOutcome.Disabled, off.Outcome);
        Assert.Null(off.RoutedPlugin);
    }

    [Fact]
    public void DuplicateCollectionsAndCaseAliases_AreStableAndOtherCollectionsRemainUnknown()
    {
        var shared = Info(0xFA09, path: "HID#SHARED");
        var alias = Info(0xFA09, path: "hid#shared");
        var feature = Info(0xFA09, page: 0xFF04, input: 8, output: 0, path: "feature");
        var snapshot = DeviceOwnershipSnapshot.Resolve(
            [shared, alias, feature], Set("Lingbao"), EmptyOwners());

        Assert.Equal(2, snapshot.Decisions.Count);
        Assert.Equal(DeviceOwnershipOutcome.Ambiguous,
            snapshot.Decisions.Single(d => d.DevicePath == shared.DevicePath).Outcome);
        Assert.Equal(DeviceOwnershipOutcome.Unknown,
            snapshot.Decisions.Single(d => d.DevicePath == feature.DevicePath).Outcome);
        Assert.Single(snapshot.ForPlugin([feature], "Aula"));
    }

    [Fact]
    public void AulaWrongAckAfterBattery_DoesNotPublishAndRecordsMchose()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, G75Ack);
        using var handle = new HidDeviceHandle(info, stream);

        Assert.Null(new AulaPlugin().ProbeForTest(handle));
        Assert.Equal("Mchose", CompxSharedIdentity.Snapshot()[CompxSharedIdentity.KeyOf(info)]);
    }

    [Fact]
    public void AulaBatteryBeforeAck_IsIgnoredUntilFreshFrameAfterAck()
    {
        var info = Info(0xFA09);
        using var stream = new DuplexStream(Battery100, AulaAck, Battery90);
        using var handle = new HidDeviceHandle(info, stream);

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
