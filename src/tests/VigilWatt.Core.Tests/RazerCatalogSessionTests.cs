using System.Reflection;
using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证雷蛇新目录、实际编解码及假传输生产事务边界。
/// 2026/12/23 15:31:38 agent
/// </summary>
public class RazerCatalogSessionTests
{
    private static HidDeviceInfo Info(ushort pid, ushort page = 1, ushort usage = 2,
        ushort feature = 91, ushort input = 0, ushort output = 0, byte? id = null,
        string path = "hid&mi_00#device", ushort vid = 0x1532) => new()
    {
        VendorId = vid, ProductId = pid, UsagePage = page, Usage = usage,
        FeatureReportLength = feature, InputReportLength = input, OutputReportLength = output,
        OutputReportId = id, DevicePath = path,
    };

    private static HidDeviceInfo Pa() => Info(0x0555, 0xFF00, 1, 0, 64, 64, 2, "hid&mi_03&col02#device");
    private static HidDeviceInfo Kraken() => Info(0x056C, 0xFF14, 1, 0, 64, 64, 2);
    private static RazerBinding Bind(HidDeviceInfo info) => Assert.IsType<RazerBinding>(RazerCatalog.Instance.Resolve(info));

    [Fact]
    public void CatalogKeepsRuntimeIdentityScopeAndSchedules()
    {
        var fast = new RazerPlugin();
        var slow = new RazerMainPollPlugin();
        Assert.True(fast.SupportsDiscoveryProbe);
        Assert.False(slow.SupportsDiscoveryProbe);
        Assert.Equal(fast.Name, slow.Name);
        Assert.NotEqual(fast.ClaimIdForTest, slow.ClaimIdForTest);
        foreach (var dev in new[] { Info(0x00E5), Info(0x00E6), Info(0x00DF), Pa(), Kraken() })
        {
            var binding = Bind(dev);
            Assert.True(binding.Allows(ActiveOperation.BatteryRead));
            Assert.True(binding.Allows(ActiveOperation.ChargingRead));
            Assert.False(binding.Allows(ActiveOperation.DpiRead));
            Assert.Equal(dev.ProductId != 0x056C, fast.CandidateForTest(dev));
            Assert.Equal(dev.ProductId == 0x056C, slow.CandidateForTest(dev));
        }
        foreach (ushort pid in new ushort[] { 0x0095, 0x0277, 0x0556, 0x0557, 0x0039, 0x0A54, 0xFFFF })
        {
            var unknown = Info(pid);
            Assert.Null(RazerCatalog.Instance.Resolve(unknown));
            Assert.False(fast.OperationForTest(unknown, ActiveOperation.BatteryRead));
            Assert.False(slow.OperationForTest(unknown, ActiveOperation.BatteryRead));
        }
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00E6, feature: 61)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00DF, path: "hid&mi_01#device")));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00DF, vid: 0x046D)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x0555, 0xFF00, 1, 0, 64, 64, 2, "hid&mi_03&col01#device")));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x056C, 0xFF14, 1, 0, 64, 64, 3)));
    }

    [Fact]
    public async Task DisabledPluginAndUnknownIdentityNeverOpenHandle()
    {
        var disabled = new GateProbe(false);
        var claims = new DeviceClaimRegistry();
        var known = Info(0x00E3, 12, 1, 91, path: "hid&mi_03#receiver");
        Assert.Empty(await disabled.AttachAsync([known], claims));
        Assert.Equal(0, disabled.OpenCount);
        Assert.Null(claims.OwnerOf(known.DevicePath));

        var enabled = new GateProbe(true);
        var unknown = Info(0x00B3, 1, 2, 91, path: "hid&mi_00#candidate");
        Assert.Empty(await enabled.AttachAsync([unknown], claims));
        Assert.Equal(0, enabled.OpenCount);
        Assert.Null(claims.OwnerOf(unknown.DevicePath));
    }

    private sealed class GateProbe(bool enabled) : RazerPluginBase
    {
        protected override bool FastGroup => true;
        public override DeviceKind Kind => DeviceKind.Mouse;
        protected override bool WritesEnabled => enabled;
        public int OpenCount { get; private set; }
        protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
        {
            OpenCount++;
            throw new InvalidOperationException("禁止打开真机");
        }
    }

    [Fact]
    public void NewBasiliskReceiverUsesExistingProtocolAndOnlyBatteryPermission()
    {
        var info = Info(0x00E3, 12, 1, 91, path: "hid&mi_03#receiver");
        var binding = Bind(info);
        Assert.Equal("razer-hid", binding.Protocol.Name);
        Assert.True(binding.Allows(ActiveOperation.BatteryRead));
        Assert.False(binding.Allows(ActiveOperation.ChargingRead));
        Assert.Equal(CapabilityState.Unverified, binding.Device.Capabilities.Of(DeviceCapability.BatteryRead));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00E3)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00E3, 12, 1, 91, path: "hid&mi_04#wrong")));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x00E3, 12, 1, 62, path: "hid&mi_03#wrong")));
        var port = new FakePort();
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        Assert.Equal(61, new RazerSession(binding, port, _ => { }).Read().Percent);
        Assert.Equal(ActiveOperation.BatteryRead, port.Sends.Single().Operation);
    }

    [Theory]
    [InlineData(0x0025, 0, 0xFF, 1, true, false)]
    [InlineData(0x007C, 0, 0x3F, 60, true, false)]
    [InlineData(0x00C1, 0, 0x1F, 60, true, false)]
    [InlineData(0x025C, 2, 0x9F, 5, true, true)]
    [InlineData(0x0062, 0, 0x1F, 400, false, false)]
    [InlineData(0x00E8, 3, 0x1F, 100, true, false)]
    [InlineData(0x00E2, 3, 0x1F, 31, true, false)]
    public void ExpandedIdentityHasExplicitTransactionInterfaceAndDelay(
        int pid, int mi, byte tid, int waitMs, bool charging, bool keyboard)
    {
        var page = (ushort)(mi == 3 && !keyboard ? 12 : 1);
        var usage = (ushort)(page == 12 ? 1 : 2);
        var binding = Bind(Info((ushort)pid, page, usage, 91, path: $"hid&mi_{mi:X2}#device"));
        Assert.False(binding.Wire.FastDiscovery);
        Assert.True(binding.Wire.FeatureOnly);
        Assert.Equal(waitMs, binding.Wire.InitialDelayMs);
        Assert.Equal(charging, binding.Allows(ActiveOperation.ChargingRead));
        Assert.Equal(keyboard ? DeviceKind.Keyboard : DeviceKind.Mouse, binding.Protocol.Kind);
        Assert.Equal(tid, RazerFrameCodec.BuildQuery(binding.Wire, ActiveOperation.BatteryRead)[1]);
        var reply = RazerViperSeCodecTests.CapturedBattery();
        reply[2] = tid;
        Assert.Equal(61, RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, reply));
        reply[10] = 0;
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, reply));
        reply[10] = 156;
        reply[2] ^= 1;
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, reply));
        Assert.Null(RazerCatalog.Instance.Resolve(Info((ushort)pid, page, usage, 91, path: $"hid&mi_{(mi+1):X2}#wrong")));
        Assert.Null(RazerCatalog.Instance.Resolve(Info((ushort)pid, page, usage, 90, path: $"hid&mi_{mi:X2}#wrong")));
    }

    [Fact]
    public void EveryBatchRuntimeIdentityResolvesItsSourceInterfaceAndOnlyDeclaredOperations()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Razer.razer-catalog.json")!;
        using var json = JsonDocument.Parse(stream);
        var ledger = json.RootElement.GetProperty("identityLedger").EnumerateArray()
            .ToDictionary(row => row.GetProperty("pid").GetString()!);
        var devices = json.RootElement.GetProperty("devices").EnumerateArray().ToArray();
        Assert.Equal(devices.Length, ledger.Values.Count(r => r.GetProperty("adaptationStatus").GetString() == "supported"));
        int expanded = 0;
        foreach (var device in devices)
        {
            var protocol = device.GetProperty("protocol").GetString()!;
            if (!protocol.StartsWith("razer-mouse-mi") && !protocol.StartsWith("razer-keyboard-mi")) continue;
            expanded++;
            var pidText = device.GetProperty("pid").GetString()!;
            var pid = Convert.ToUInt16(pidText, 16);
            var evidence = ledger[pidText].GetProperty("sources").GetProperty("batterytray");
            int mi = evidence.GetProperty("usbInterface").GetInt32();
            bool consumer = mi == 3 && device.GetProperty("kind").GetString() == "mouse";
            var binding = Bind(Info(pid, consumer ? (ushort)12 : (ushort)1,
                consumer ? (ushort)1 : (ushort)2, 91, path: $"hid&mi_{mi:X2}#device"));
            Assert.Equal(protocol, binding.Protocol.Name);
            Assert.Equal(Convert.ToByte(evidence.GetProperty("transaction").GetString(), 16),
                RazerFrameCodec.BuildQuery(binding.Wire, ActiveOperation.BatteryRead)[1]);
            Assert.Equal(evidence.GetProperty("waitMs").GetInt32(), binding.Wire.InitialDelayMs);
            Assert.False(binding.Allows(ActiveOperation.DpiRead));
            Assert.False(binding.Allows(ActiveOperation.IdentityQuery));
            Assert.Equal(device.GetProperty("activeOperations").EnumerateArray().Any(x => x.GetString() == "chargingRead"),
                binding.Allows(ActiveOperation.ChargingRead));
        }
        Assert.True(expanded >= 93);
    }

    [Fact]
    public void NewDirectoryDoesNotProbeAmbiguousSameIdentityCollections()
    {
        var slow = new RazerMainPollPlugin();
        var first = Info(0x00C1, path: "hid&mi_00&col01#receiver");
        var second = Info(0x00C1, path: "hid&mi_00&col02#receiver");
        Assert.True(slow.CandidateForTest(first));
        Assert.True(slow.CandidateForTest(second));
        Assert.Equal(2, slow.SkipsForTest([first, second]).Count);
        Assert.Empty(slow.SkipsForTest([first]));
        Assert.False(new RazerPlugin().CandidateForTest(first));
    }

    [Fact]
    public void ExistingRequestFramesMatchIndependentBaselineOracles()
    {
        var legacy = Bind(Info(0x00E6)).Wire;
        var se = Bind(Info(0x00DF)).Wire;
        var pa = Bind(Pa()).Wire;
        var kraken = Bind(Kraken()).Wire;
        foreach (var (op, featureCommand, audioCommand) in new[]
        {
            (ActiveOperation.BatteryRead, (byte)0x80, (byte)0x21),
            (ActiveOperation.ChargingRead, (byte)0x84, (byte)0x2A),
        })
        {
            Assert.Equal(RazerCodec.BuildRequest(featureCommand, 0x1F), RazerFrameCodec.BuildQuery(legacy, op));
            Assert.Equal(RazerViperSeCodec.CreateQuery(featureCommand), RazerFrameCodec.BuildQuery(se, op));
            Assert.Equal(RazerHeadsetCodec.CreateQuery(audioCommand), RazerFrameCodec.BuildQuery(pa, op));
            Assert.Equal(RazerKrakenCodec.BuildQuery(audioCommand), RazerFrameCodec.BuildQuery(kraken, op));
        }
        foreach (bool on in new[] { false, true })
            Assert.Equal(RazerHeadsetCodec.CreateRemoteMode(on), RazerFrameCodec.BuildRemoteMode(pa, on));
        Assert.Throws<ArgumentOutOfRangeException>(() => RazerFrameCodec.BuildQuery(se, ActiveOperation.RateRead));
    }

    [Fact]
    public void ExistingResponsesPreserveDifferentScalingAndRejectBadFrames()
    {
        var legacy = Bind(Info(0x00E6)).Wire;
        var se = Bind(Info(0x00DF)).Wire;
        var frame = RazerViperSeCodecTests.CapturedBattery();
        for (int raw = 0; raw <= 255; raw++)
        {
            frame[10] = (byte)raw;
            RazerViperSeCodecTests.UpdateChecksum(frame);
            Assert.True(RazerViperSeCodec.TryParseBattery(frame, out int expectedSe));
            Assert.Equal(expectedSe, RazerFrameCodec.Read(se, ActiveOperation.BatteryRead, frame));
            Assert.Equal(RazerCodec.ToPercent(0x00E6, raw), RazerFrameCodec.Read(legacy, ActiveOperation.BatteryRead, frame));
        }
        frame[89] ^= 1;
        Assert.Null(RazerFrameCodec.Read(se, ActiveOperation.BatteryRead, frame));
        frame[1] = 1;
        Assert.Null(RazerFrameCodec.Read(legacy, ActiveOperation.BatteryRead, frame));
        Assert.Equal(79, RazerFrameCodec.Read(Bind(Pa()).Wire, ActiveOperation.BatteryRead, RazerHeadsetCodecTests.Battery()));
        Assert.Null(RazerFrameCodec.Read(Bind(Pa()).Wire, ActiveOperation.ChargingRead, RazerHeadsetCodecTests.Battery()));
        Assert.Equal(63, RazerFrameCodec.Read(Bind(Kraken()).Wire, ActiveOperation.BatteryRead, KrakenReply()));
    }

    private static byte[] KrakenReply() => Convert.FromHexString(
        "020260000000050080802101013F0000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000007900");

    [Fact]
    public void BatteryPermissionAndChargingPermissionAreIndependent()
    {
        var port = new FakePort();
        port.Allowed = op => op == ActiveOperation.BatteryRead;
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        var session = new RazerSession(Bind(Info(0x00E6)), port, _ => { });
        var result = session.Read();
        Assert.Equal(RazerAttempt.Answered, result.Attempt);
        Assert.Equal(61, result.Percent);
        Assert.Equal(ChargingState.Unknown, result.Charging);
        Assert.Single(port.Sends);
        Assert.Equal(ActiveOperation.BatteryRead, port.Sends[0].Operation);
    }

    [Fact]
    public void AlternatingSessionDoesNotStarveBatteryWhenChargingIsDenied()
    {
        var port = new FakePort();
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        var session = new RazerSession(Bind(Info(0x00DF)), port, _ => { });
        Assert.Equal(61, session.Read(probe: true).Percent);
        port.Allowed = op => op == ActiveOperation.BatteryRead;
        Assert.Equal(61, session.Read().Percent);
        Assert.All(port.Sends, x => Assert.Equal(ActiveOperation.BatteryRead, x.Operation));
        Assert.Equal(2, port.Sends.Count);
    }

    [Fact]
    public void RevocationAndUnknownWriteDoNotResendOrChangeTransport()
    {
        var port = new FakePort { Allowed = _ => false };
        var session = new RazerSession(Bind(Info(0x00E6)), port, _ => { });
        Assert.Equal(RazerAttempt.NotAttempted, session.Read().Attempt);
        Assert.Empty(port.Sends);
        port.Allowed = _ => true;
        port.NextWrite = HidWriteOutcome.InFlightUnknown;
        Assert.Equal(RazerAttempt.TransportUnknown, session.Read().Attempt);
        Assert.Single(port.Sends);
        Assert.True(port.Sends[0].Feature);
        Assert.Equal(0, port.ReadCount);
    }

    [Fact]
    public void SeAlternatesByOperationAndNewSessionDoesNotReuseState()
    {
        var binding = Bind(Info(0x00DF));
        var port = new FakePort();
        var nextBattery = RazerViperSeCodecTests.CapturedBattery();
        nextBattery[10] = 151;
        RazerViperSeCodecTests.UpdateChecksum(nextBattery);
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        port.Replies.Enqueue(RazerViperSeCodecTests.CapturedDischarging());
        port.Replies.Enqueue(nextBattery);
        var session = new RazerSession(binding, port, _ => { });
        var probed = session.Read(probe: true);
        Assert.Equal(61, probed.Percent);
        Assert.Equal(ChargingState.Unknown, probed.Charging);
        var charged = session.Read();
        Assert.Null(charged.Percent);
        Assert.Equal(ChargingState.Discharging, charged.Charging);
        var rechecked = session.Read();
        Assert.Equal(59, rechecked.Percent);
        Assert.Equal(ChargingState.Unknown, rechecked.Charging);
        Assert.Equal(new[]
        {
            ActiveOperation.BatteryRead, ActiveOperation.ChargingRead, ActiveOperation.BatteryRead,
        }, port.Sends.Select(x => x.Operation));
        var next = new FakePort();
        next.Replies.Enqueue(RazerViperSeCodecTests.CapturedBattery());
        Assert.Equal(ChargingState.Unknown, new RazerSession(binding, next, _ => { }).Read().Charging);
        Assert.Equal(ActiveOperation.BatteryRead, next.Sends.Single().Operation);
    }

    [Fact]
    public void PaSessionIsBoundedAndDoesNotBypassRevocationOnRelease()
    {
        var binding = Bind(Pa());
        var port = new FakePort();
        port.Replies.Enqueue(null); // passive drain ends
        port.Replies.Enqueue(RazerHeadsetCodecTests.Battery());
        var result = new RazerSession(binding, port, _ => { }).Read(probe: true);
        Assert.Equal(RazerAttempt.Answered, result.Attempt);
        Assert.Equal(79, result.Percent);
        Assert.Equal(4, port.Sends.Count);
        Assert.Equal(RazerFrameCodec.BuildRemoteMode(binding.Wire, false), port.Sends.Last().Frame);

        var revoked = new FakePort();
        revoked.Replies.Enqueue(null);
        revoked.AfterSend = () => revoked.Allowed = _ => false;
        var session = new RazerSession(binding, revoked, _ => { });
        Assert.Equal(RazerAttempt.TransportUnknown, session.Read().Attempt);
        Assert.Single(revoked.Sends);
        revoked.Allowed = _ => true;
        Assert.Equal(RazerAttempt.NotAttempted, session.Read().Attempt);
        Assert.Single(revoked.Sends);
    }

    [Fact]
    public void PaReleaseUsesTransportCompletionButUnknownReleaseBlocksPath()
    {
        var binding = Bind(Pa());
        var port = new FakePort
        {
            WriteResult = frame => frame[10] == 0xE1 && frame[11] == 0
                ? HidWriteOutcome.InFlightUnknown : HidWriteOutcome.Completed,
        };
        port.Replies.Enqueue(null);
        port.Replies.Enqueue(RazerHeadsetCodecTests.Battery());
        var session = new RazerSession(binding, port, _ => { });
        Assert.Equal(RazerAttempt.TransportUnknown, session.Read(probe: true).Attempt);
        Assert.True(session.Blocked);
        int sends = port.Sends.Count;
        Assert.Equal(RazerFrameCodec.BuildRemoteMode(binding.Wire, false), port.Sends.Last().Frame);
        Assert.Equal(RazerAttempt.NotAttempted, session.Read().Attempt);
        Assert.Equal(sends, port.Sends.Count);
    }

    [Fact]
    public void KrakenMaintainsOneSendPerPoll()
    {
        var port = new FakePort();
        port.Replies.Enqueue(KrakenReply());
        port.Replies.Enqueue(KrakenReply());
        var session = new RazerSession(Bind(Kraken()), port, _ => { });
        Assert.Equal(63, session.Read(probe: true).Percent);
        Assert.Single(port.Sends);
        Assert.Equal(63, session.Read().Percent);
        Assert.Equal(2, port.Sends.Count);
        Assert.All(port.Sends, x => Assert.Equal(ActiveOperation.BatteryRead, x.Operation));
    }

    private sealed class FakePort : IRazerPort
    {
        public Queue<byte[]?> Replies { get; } = new();
        public List<(bool Feature, ActiveOperation Operation, byte[] Frame)> Sends { get; } = new();
        public Func<ActiveOperation, bool> Allowed { get; set; } = _ => true;
        public HidWriteOutcome NextWrite { get; set; } = HidWriteOutcome.Completed;
        public Func<byte[], HidWriteOutcome>? WriteResult { get; set; }
        public Action? AfterSend { get; set; }
        public int ReadCount { get; private set; }

        public bool Allows(ActiveOperation operation) => Allowed(operation);
        public HidWriteOutcome Feature(byte id, byte[] payload, ActiveOperation op) => Submit(true, payload, op);
        public HidWriteOutcome Output(byte[] report, TimeSpan timeout, ActiveOperation op) => Submit(false, report, op);
        public byte[]? GetFeature(byte id, ActiveOperation op) => Read();
        public byte[]? ReadInput(TimeSpan timeout) => Read();

        private HidWriteOutcome Submit(bool feature, byte[] frame, ActiveOperation op)
        {
            if (!Allowed(op)) return HidWriteOutcome.NotAttempted;
            Sends.Add((feature, op, frame));
            AfterSend?.Invoke();
            return WriteResult?.Invoke(frame) ?? NextWrite;
        }

        private byte[]? Read()
        {
            ReadCount++;
            return Replies.Count > 0 ? Replies.Dequeue() : null;
        }
    }
}
