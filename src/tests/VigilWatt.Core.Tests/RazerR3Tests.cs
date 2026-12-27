using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 雷蛇 R3 运行身份、复合协议、会话保护与低频边界的离线回归。
/// 2026/12/23 16:08:00 agent
/// </summary>
public class RazerR3Tests
{
    private static HidDeviceInfo Info(ushort pid, ushort page, ushort usage, int mi = 0, ushort feature = 0, byte id = 2, string serial = "") => new()
    {
        VendorId = 0x1532, ProductId = pid, UsagePage = page, Usage = usage,
        FeatureReportLength = feature, InputReportLength = feature == 0 ? (ushort)64 : (ushort)0,
        OutputReportLength = feature == 0 ? (ushort)64 : (ushort)0,
        OutputReportId = id, SerialNumber = serial, DevicePath = $"hid&pid_{pid:X4}&mi_{mi:X2}#device",
    };
    private static RazerBinding Bind(HidDeviceInfo info) => Assert.IsType<RazerBinding>(RazerCatalog.Instance.Resolve(info));
    private static HidDeviceInfo V3(ushort pid) => Info(pid, 0xFF14, 1, 5);
    private static HidDeviceInfo Ys() => Info(0x0550, 0xFF00, 1);
    private static HidDeviceInfo Mac() => Info(0x0552, 0xFF00, 0, id: 1);
    private static HidDeviceInfo V3X() => Info(0x057D, 0xFF82, 1, feature: 64);
    private static RazerBinding BindMac() => Bind(Ys()) with
    {
        Wire = RazerCatalog.Instance.WireProfileForTest("razer-race-mac"),
    };

    [Fact]
    public void R3IdentityLedgerAndActualRuntimeAgree()
    {
        using var stream = typeof(RazerCatalog).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.Razer.razer-catalog.json")!;
        using var document = JsonDocument.Parse(stream);
        var ledger = document.RootElement.GetProperty("identityLedger").EnumerateArray().ToArray();
        var runtime = document.RootElement.GetProperty("devices").EnumerateArray().ToArray();
        Assert.Equal(runtime.Length, ledger.Count(r => r.GetProperty("adaptationStatus").GetString() == "supported"));
        Assert.Equal(119, runtime.Length);
        var cases = new[]
        {
            Info(0x00A4, 1, 2, feature: 91), Info(0x00B3, 1, 2, feature: 91),
            Info(0x051C, 0xFF00, 1, 5, 64), Info(0x0528, 0xFF00, 1, feature: 64),
            Info(0x053A, 0xFF00, 0, id: 1), Info(0x0A49, 0xFF00, 1, 3),
            Ys(), Info(0x0565, 0xFF14, 1), Info(0x056B, 0xFF14, 1),
            Info(0x056E, 0xFF14, 1), Info(0x0574, 0xFF14, 1, 3),
            V3(0x0576), V3(0x0577), V3(0x0579), V3(0x057A), V3(0x0A4E), V3(0x0A55),
            Info(0x057C, 0xFF82, 1, feature: 64), V3X(), Info(0x0A5B, 0xFF82, 1, feature: 64),
        };
        var plugin = new RazerMainPollPlugin();
        foreach (var info in cases)
        {
            var binding = Bind(info);
            Assert.True(plugin.CandidateForTest(info));
            Assert.False(new RazerPlugin().CandidateForTest(info));
            Assert.True(binding.Allows(ActiveOperation.BatteryRead));
            Assert.Equal(info.ProductId != 0x0550, binding.Allows(ActiveOperation.ChargingRead));
            Assert.False(binding.Allows(ActiveOperation.DpiRead));
            Assert.False(binding.Allows(ActiveOperation.IdentityQuery));
        }
        Assert.Equal(20, cases.Length);
        Assert.Null(RazerCatalog.Instance.Resolve(Mac()));
        var paused = ledger.Single(row => row.GetProperty("pid").GetString() == "0552");
        Assert.Equal("pending", paused.GetProperty("adaptationStatus").GetString());
        Assert.Empty(paused.GetProperty("activeOperations").EnumerateArray());
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x057D, 0xFF90, 1, feature: 64)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x0A54, 0xFF82, 1, feature: 64)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x0574, 0xFF14, 1, 4)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x051C, 0xFF00, 1, 3, 64)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x0552, 0xFF00, 1, id: 1)));
        Assert.Null(RazerCatalog.Instance.Resolve(Info(0x0550, 0xFF00, 1, id: 1)));
    }

    [Fact]
    public void V3WakePaddingAndCrossHandleCadence()
    {
        var pro = Bind(V3(0x0577));
        Assert.Equal(300000, pro.Wire.MinPollIntervalMs);
        var wake = RazerFrameCodec.BuildV3Wake(pro.Wire, 0);
        Assert.Equal(2, wake[10]);
        Assert.Equal(0, wake[9]);
        Assert.Equal(4, wake[6]);
        Assert.Equal(Xor(wake, 0, 62), wake[62]);
        var request = RazerFrameCodec.BuildQuery(pro.Wire, ActiveOperation.BatteryRead);
        Assert.Equal(5, request[6]);
        Assert.Equal(0x80, request[9]);
        Assert.Equal(4, RazerFrameCodec.BuildQuery(Bind(V3(0x057A)).Wire, ActiveOperation.BatteryRead)[6]);
        var plugin = new RazerMainPollPlugin();
        Assert.True(plugin.BeginForTest(V3(0x0577)));
        Assert.False(plugin.BeginForTest(V3(0x0577)));
        Assert.False(plugin.BeginForTest(V3(0x0576)));
        Assert.Empty(plugin.SkipsForTest([Info(0x0576, 0xFF14, 1, 5, serial: "A"),
            Info(0x0577, 0xFF14, 1, 5, serial: "B")]));
        Assert.Contains(V3(0x0577).DevicePath, plugin.SkipsForTest([V3(0x0576), V3(0x0577)]));
    }

    [Fact]
    public void V3OneWakeRoundUsesOnlyKnownReads()
    {
        var port = new Port();
        port.AfterWrite = bytes =>
        {
            if (bytes[9] == 0x80)
                port.Replies.Enqueue(Report02(0x60, 0x80, bytes[10], bytes[10] == 0x21 ? (byte)61 : (byte)1));
        };
        var session = new RazerSession(Bind(V3(0x0577)), port, _ => { });
        var result = session.Read();
        Assert.Equal(61, result.Percent);
        Assert.Equal(ChargingState.Charging, result.Charging);
        Assert.Equal(new byte[] { 2, 0x2a, 0x2a, 0x21 }, port.Sends.Select(x => x.Bytes[10]));
        Assert.Equal(5, port.Sends[^1].Bytes[6]);
        Assert.Equal(2, port.Sends.Count(s => s.Bytes[9] == 0));
        Assert.Equal(ActiveOperation.ChargingRead, port.Sends[2].Op);
        Assert.Equal(ActiveOperation.BatteryRead, port.Sends[3].Op);
        port.Sends.Clear();
        Assert.Equal(61, session.Read().Percent);
        Assert.Equal(2, port.Sends.Count); // session after the plugin's next allowed round
    }

    [Fact]
    public void PaBarracudaDoesNotReuseBlackSharkFrames()
    {
        var b = Bind(Info(0x053A, 0xff00, 0, id: 1));
        var q = RazerFrameCodec.BuildQuery(b.Wire, ActiveOperation.BatteryRead);
        Assert.Equal(new byte[] { 1, 128, 8, 80, 65, 8, 8, 3, 33 }, q[..9]);
        var r = new byte[64]; r[0] = 1; r[3] = 80; r[4] = 73;
        r[13] = 33; r[14] = 1; r[15] = 1; r[16] = 42;
        Assert.Equal(42, RazerFrameCodec.Read(b.Wire, ActiveOperation.BatteryRead, r));
        r[15] = 0;
        Assert.Null(RazerFrameCodec.Read(b.Wire, ActiveOperation.BatteryRead, r));
    }

    [Fact]
    public void MediaTekSequenceDomainAckAndChecksumAreIndependent()
    {
        var binding = Bind(Info(0x0565, 0xFF14, 1));
        byte[] frame = Report02(0x65, 0x80, 0x21, 61);
        Assert.Equal(61, RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, frame, 0x65));
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, frame, 0x66));
        frame[9] = 0; frame[62] = Xor(frame, 1, 62);
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, frame, 0x65));
        var cable = Bind(Info(0x056E, 0xFF14, 1));
        Assert.Equal(61, RazerFrameCodec.Read(cable.Wire, ActiveOperation.BatteryRead, frame, 0x65));
        frame[11] = 2; frame[62] = Xor(frame, 1, 62);
        Assert.Null(RazerFrameCodec.Read(cable.Wire, ActiveOperation.BatteryRead, frame, 0x65));
        frame[11] = 1; frame[62] = (byte)(Xor(frame, 1, 62) ^ 1);
        Assert.Null(RazerFrameCodec.Read(cable.Wire, ActiveOperation.BatteryRead, frame, 0x65));
    }

    [Fact]
    public void Feature07ExcludesReportIdAndRejectsBusyOrWrongTransaction()
    {
        var binding = Bind(V3X());
        var bytes = RazerFrameCodec.BuildQuery(binding.Wire, ActiveOperation.BatteryRead, 0x42);
        Assert.Equal(63, bytes.Length);
        Assert.Equal(0x42, bytes[1]);
        Assert.Equal(Xor(bytes, 2, 60), bytes[61]);
        var response = new byte[64];
        response[0] = 7; response[1] = 2; response[2] = 0x42;
        response[6] = 2; response[7] = 7; response[8] = 0x80; response[10] = 67;
        response[62] = Xor(response, 3, 61);
        Assert.Equal(67, RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, response, 0x42));
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, response, 0x43));
        response[1] = 1;
        Assert.Null(RazerFrameCodec.Read(binding.Wire, ActiveOperation.BatteryRead, response, 0x42));
    }

    [Fact]
    public void AvneraCombinedReadingNeverPublishesInflatedChargingLevel()
    {
        var binding = Bind(Info(0x0528, 0xFF00, 1, feature: 64));
        var port = new Port();
        var stale = Avnera(1, 30); stale[1] = 1;
        port.Replies.Enqueue(stale); port.Replies.Enqueue(Avnera(9, 80));
        var session = new RazerSession(binding, port, _ => { });
        var result = session.Read();
        Assert.Equal(RazerAttempt.Answered, result.Attempt);
        Assert.Null(result.Percent);
        Assert.Equal(ChargingState.Charging, result.Charging);
        Assert.Single(port.Sends);
        Assert.Equal(255, port.Sends[0].Id);
        Assert.Equal(new byte[] { 0x0a, 0, 0xfd, 4, 0x12, 0xf1, 2, 5 }, port.Sends[0].Bytes[..8]);
        port.Replies.Enqueue(Avnera(1, 30));
        result = session.Read();
        Assert.Equal(30, result.Percent);
        Assert.Equal(ChargingState.Discharging, result.Charging);
    }

    [Fact]
    public void YsReplyStreamAndCrcAreBounded()
    {
        var packet = RazerSession.BuildRaceFrame(false, 0x0e, 1, [2, 0xe1, 1]);
        var crc = (ushort)(packet[3] | packet[4] << 8);
        Assert.Equal((ushort)0x3e33, crc); // independently computed fixture
        var buffer = new List<byte>();
        byte[] reply = RaceMessage([0x0e, 0x81, 0], 0x0e);
        RazerSession.AppendRace(buffer, WrapRace(reply[..7], false), false);
        Assert.Null(RazerSession.TakeRace(buffer));
        RazerSession.AppendRace(buffer, WrapRace(reply[7..], false), false);
        Assert.Equal(reply, RazerSession.TakeRace(buffer));
        Assert.Empty(buffer);
        Assert.Equal(38, RazerSession.VoltagePercent(3822));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RaceOnlyPublishesAfterConfirmedRemoteRelease(bool mac)
    {
        var port = RacePort(mac);
        var result = new RazerSession(mac ? BindMac() : Bind(Ys()), port, _ => { }).Read();
        Assert.Equal(RazerAttempt.Answered, result.Attempt);
        Assert.Equal(mac ? 38 : 72, result.Percent);
        Assert.Equal(ChargingState.Unknown, result.Charging);
        Assert.Equal(mac ? 4 : 3, port.Sends.Count);
        Assert.All(port.Sends, s => Assert.Equal(ActiveOperation.BatteryRead, s.Op));
        Assert.Equal(0, port.Sends[^1].Bytes[mac ? 9 : 11]);
    }

    [Fact]
    public void RaceRevocationPreventsReleaseAndPermanentlyBlocksSession()
    {
        var port = RacePort(false);
        var original = port.AfterWrite;
        port.AfterWrite = bytes =>
        {
            original!(bytes);
            if (bytes[7] == 8) port.WriteAllowed = false;
        };
        var session = new RazerSession(Bind(Ys()), port, _ => { });
        Assert.Equal(RazerAttempt.TransportUnknown, session.Read().Attempt);
        Assert.True(session.Blocked);
        Assert.Equal(2, port.Sends.Count);
        port.WriteAllowed = true;
        Assert.Equal(RazerAttempt.NotAttempted, session.Read().Attempt);
        Assert.Equal(2, port.Sends.Count);
    }

    [Fact]
    public void RaceAppModeCommitWithoutAckBlocksWithoutInventedRecovery()
    {
        var port = new Port();
        var session = new RazerSession(BindMac(), port, _ => { });
        Assert.Equal(RazerAttempt.TransportUnknown, session.Read().Attempt);
        Assert.True(session.Blocked);
        Assert.Single(port.Sends);
        Assert.Equal(0x40, port.Sends[0].Bytes[1]);
        Assert.Equal(RazerAttempt.NotAttempted, session.Read().Attempt);
        Assert.Single(port.Sends);
    }

    private static byte Xor(byte[] data, int start, int end)
    {
        byte value = 0;
        for (int i = start; i < end; i++) value ^= data[i];
        return value;
    }
    private static byte[] Report02(byte sequence, byte domain, byte command, byte value)
    {
        byte[] r = new byte[64]; r[0] = 2; r[1] = 2; r[2] = sequence;
        r[6] = 5; r[8] = 0x80; r[9] = domain; r[10] = command;
        r[11] = 1; r[12] = 1; r[13] = value; r[62] = Xor(r, 1, 62);
        return r;
    }
    private static byte[] Avnera(byte power, byte level)
    {
        byte[] r = new byte[64]; new byte[] { 0xff, 0x0f, 5, 0xfe, 0x12, 4, 0x1f, 8, 5 }.CopyTo(r, 0);
        r[11] = power; r[12] = 0x0e; r[13] = 0xe0; r[14] = level; return r;
    }
    private static byte[] RaceMessage(byte[] payload, byte group)
    {
        byte[] r = new byte[10 + payload.Length]; r[0] = 0x50; r[1] = 0x49; r[2] = group;
        r[8] = (byte)payload.Length; payload.CopyTo(r, 10); return r;
    }
    private static byte[] WrapRace(byte[] message, bool mac)
    {
        byte[] r = new byte[64]; r[0] = mac ? (byte)1 : (byte)2;
        int offset = mac ? 3 : 2; if (mac) r[1] = 0x80;
        r[offset - 1] = (byte)message.Length; message.CopyTo(r, offset);
        return r;
    }
    private static Port RacePort(bool mac)
    {
        var port = new Port();
        port.AfterWrite = bytes =>
        {
            if (mac && bytes[1] == 0x40)
            {
                byte[] ack = new byte[64]; ack[0] = 1; ack[1] = 0x40; ack[2] = 1; ack[3] = 1;
                port.Replies.Enqueue(ack); return;
            }
            int offset = mac ? 3 : 5;
            byte group = bytes[offset + 2], seq = bytes[offset + 3];
            byte[] payload = group switch
            {
                0x0e => [group, (byte)(0x80 | seq), 0],
                6 => [6, (byte)(0x80 | seq), 0, 0xee, 0x0e], // 3822mV
                8 => [0x21, 1, 1, 72],
                _ => throw new InvalidOperationException(),
            };
            port.Replies.Enqueue(WrapRace(RaceMessage(payload, group), mac));
        };
        return port;
    }

    private sealed class Port : IRazerPort
    {
        public bool WriteAllowed = true;
        public Queue<byte[]?> Replies { get; } = new();
        public List<(byte Id, byte[] Bytes, ActiveOperation Op)> Sends { get; } = new();
        public Action<byte[]>? AfterWrite;
        public bool Allows(ActiveOperation operation) => WriteAllowed;
        public HidWriteOutcome Feature(byte id, byte[] bytes, ActiveOperation op) => Send(id, bytes, op);
        public HidWriteOutcome Output(byte[] bytes, TimeSpan timeout, ActiveOperation op) => Send(bytes[0], bytes, op);
        private HidWriteOutcome Send(byte id, byte[] bytes, ActiveOperation op)
        {
            if (!Allows(op)) return HidWriteOutcome.NotAttempted;
            Sends.Add((id, bytes, op)); AfterWrite?.Invoke(bytes); return HidWriteOutcome.Completed;
        }
        public byte[]? GetFeature(byte id, ActiveOperation operation) => ReadInput(TimeSpan.Zero);
        public byte[]? ReadInput(TimeSpan timeout) => Replies.Count > 0 ? Replies.Dequeue() : null;
        public byte[]? GetInputReport(byte id, ActiveOperation operation)
        {
            byte[] reply = new byte[64]; reply[0] = id; reply[1] = (byte)'O'; return reply;
        }
    }
}
