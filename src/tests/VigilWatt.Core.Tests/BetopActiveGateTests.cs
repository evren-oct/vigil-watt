using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Betop;
using VigilWatt.Core.Plugins.Protocol;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 北通主动查询安全门控——未验证设备只被动监听，已验证设备保持查询。
/// 2026/11/19 10:00:00 20211
/// 授权由目录 activeOperations 决定，见 docs/hardware/safety.md §3 与 betop.md §1.3。
/// </summary>
public sealed class BetopActiveGateTests
{
    private const string ProtocolsResource = "VigilWatt.Core.Plugins.Betop.specs.betop.protocols.json";
    private const string CatalogResource = "VigilWatt.Core.Plugins.Betop.betop-catalog.json";

    private static readonly ProtocolEngine Engine = ProtocolEngine.Load(ProtocolsResource, CatalogResource);

    /// <summary>固定查询帧的测试规格：真实北通查询要读 HID caps，临时文件句柄读不到，只能这样测主动分支。</summary>
    private static readonly ProtocolEngine GateEngine = ProtocolEngine.FromJson(GateProtocols, GateDevices);

    private const string GateProtocols = """
        {
          "vendors": ["0x20BC"],
          "protocols": {
            "gate-active-only": {
              "kind": "gamepad",
              "implementation": "data",
              "pollable": true,
              "probeWindowMs": 30,
              "interface": { "usagePage": 255, "usage": 3, "inputLength": 64 },
              "active": {
                "query": { "length": 64, "hex": "02 15" },
                "windowMs": 50,
                "attempts": 1,
                "response": {
                  "reportId": [2],
                  "tryOffsets": [0, 1],
                  "length": { "min": 64 },
                  "prefix": [ { "offset": 1, "value": 21 } ],
                  "requirePercent": true,
                  "fields": {
                    "percent": { "offset": 2 },
                    "charge": { "offset": 4, "mask": 15, "nonZero": true }
                  }
                }
              }
            }
          }
        }
        """;

    private const string GateDevices = """
        {
          "brand": "北通",
          "devices": [
            { "vid": "0x20bc", "pid": "0x5158", "model": "测试授权", "kind": "gamepad",
              "protocol": "gate-active-only",
              "capabilities": { "batteryRead": "supported" } },
            { "vid": "0x20bc", "pid": "0x516f", "model": "测试未验证", "kind": "gamepad",
              "protocol": "gate-active-only" }
          ]
        }
        """;

    private static HidDeviceInfo Info(
        ushort pid, ushort vid = 0x20BC, ushort page = 0x00FF, ushort usage = 0x0003, ushort length = 64, byte? reportId = null, ushort? outputLength = null, string? path = null)
        => new()
        {
            DevicePath = path ?? $@"\\?\HID#VID_{vid:X4}&PID_{pid:X4}#{page:X4}-{usage:X4}-{length}",
            VendorId = vid,
            ProductId = pid,
            UsagePage = page,
            Usage = usage,
            InputReportLength = length,
            OutputReportLength = outputLength ?? length,
            OutputReportId = reportId,
        };

    private static DeviceRef RefOf(HidDeviceInfo info)
        => new("test", info.DevicePath, info.VendorId, info.ProductId);

    private static byte[] Status15(byte percent, byte charge = 0x50)
    {
        var frame = new byte[64];
        frame[0] = 0x02;
        frame[1] = 0x15;
        frame[2] = percent;
        frame[4] = charge;
        return frame;
    }

    private static byte[] Zeus(byte raw1, byte raw23)
    {
        var frame = new byte[24];
        frame[0] = 0x04;
        frame[1] = raw1;
        frame[23] = raw23;
        return frame;
    }

    private static byte[] ActiveExchange(byte percent)
    {
        var input = new byte[128];
        Array.Copy(Status15(percent), 0, input, 64, 64);
        return input;
    }

    [Fact]
    public async Task UnverifiedProbe_DoesNotWrite()
    {
        var info = Info(0x516F);
        using var fake = new TrackingHandle(info, []);

        var probe = await GateEngine.ProbeAsync(fake.Handle, writesEnabled: true, activeAllowed: false);

        Assert.Null(probe);
        Assert.Equal(0, fake.Length);
    }

    [Fact]
    public async Task DefaultEngineCalls_DenyActiveQueryWithoutExplicitPermission()
    {
        var info = Info(0x5158);
        using var probeFake = new TrackingHandle(info, [], outputReportId: 2);
        Assert.Null(await GateEngine.ProbeAsync(probeFake.Handle, writesEnabled: true));
        Assert.Equal(0, probeFake.Length);

        using var pollFake = new TrackingHandle(info, [], outputReportId: 2);
        var outcome = GateEngine.Poll(
            pollFake.Handle, RefOf(info), "gate-active-only", writesEnabled: true);
        Assert.Equal(PollAttempt.NotAttempted, outcome.Attempt);
        Assert.Equal(0, pollFake.Length);
    }

    [Fact]
    public void UnverifiedPoll_ReturnsNotAttemptedWithoutWrite()
    {
        var info = Info(0x516F);
        using var fake = new TrackingHandle(info, []);

        var outcome = GateEngine.Poll(
            fake.Handle, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: false);

        Assert.Equal(PollAttempt.NotAttempted, outcome.Attempt);
        Assert.Equal(0, fake.Length);
    }

    [Fact]
    public async Task UnverifiedPassiveFrame_IsStillRead()
    {
        var info = Info(0x516F);
        using var fake = new TrackingHandle(info, Status15(93));

        var probe = await Engine.ProbeAsync(fake.Handle, writesEnabled: true, activeAllowed: false);

        Assert.NotNull(probe);
        Assert.Equal("betop-status15", probe.Value.Protocol);
        Assert.Equal(93, probe.Value.Percent);
        Assert.Equal(ChargingState.Discharging, probe.Value.Charging);
        Assert.Equal(64, fake.Length);
    }

    [Fact]
    public async Task VerifiedProbe_StillSendsQueryAndParsesReply()
    {
        var info = Info(0x5158);
        using var fake = new TrackingHandle(info, ActiveExchange(78));

        var probe = await GateEngine.ProbeAsync(fake.Handle, writesEnabled: true, activeAllowed: true);

        Assert.NotNull(probe);
        Assert.Equal(78, probe.Value.Percent);
        Assert.Equal(ChargingState.Discharging, probe.Value.Charging);
    }

    [Fact]
    public void VerifiedPoll_KeepsActiveQueryBehavior()
    {
        var info = Info(0x5158);
        using var fake = new TrackingHandle(info, ActiveExchange(78));

        var outcome = GateEngine.Poll(
            fake.Handle, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: true);

        Assert.Equal(PollAttempt.Answered, outcome.Attempt);
        Assert.Equal(78, outcome.Percent);
        Assert.Equal(ChargingState.Discharging, outcome.Charging);
    }

    [Fact]
    public async Task UnregisteredInterfaceMatch_DoesNotGetActiveQuery()
    {
        var info = Info(0x9999);
        Assert.NotNull(GateEngine.Resolve(info));
        Assert.Null(GateEngine.DeviceOf(info));
        Assert.Equal(CapabilityState.Unverified,
            GateEngine.CapabilityOf(info, DeviceCapability.BatteryRead));

        using var probeFake = new TrackingHandle(info, []);
        var probe = await GateEngine.ProbeAsync(
            probeFake.Handle, writesEnabled: true, activeAllowed: false);
        Assert.Null(probe);
        Assert.Equal(0, probeFake.Length);

        using var pollFake = new TrackingHandle(info, []);
        var outcome = GateEngine.Poll(
            pollFake.Handle, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: false);
        Assert.Equal(PollAttempt.NotAttempted, outcome.Attempt);
        Assert.Equal(0, pollFake.Length);
    }

    [Fact]
    public async Task ZeusPassiveOnly_KeepsExistingBehavior()
    {
        var info = Info(0x5073, page: 0xFF00, usage: 0x0002, length: 24);
        Assert.False(Engine.SpecOf("betop-zeus-keyevent")!.Pollable);

        using var fake = new TrackingHandle(info, Zeus(0x02, 0x58));
        var probe = await Engine.ProbeAsync(fake.Handle, writesEnabled: true, activeAllowed: false);

        Assert.NotNull(probe);
        Assert.Equal("betop-zeus-keyevent", probe.Value.Protocol);
        Assert.Equal(80, probe.Value.Percent);
        Assert.Equal(24, fake.Length);

        var outcome = Engine.Poll(
            fake.Handle, RefOf(info), "betop-zeus-keyevent", writesEnabled: true, activeAllowed: false);
        Assert.Equal(PollAttempt.NotAttempted, outcome.Attempt);
    }

    [Fact]
    public async Task WritesDisabled_DoesNotWriteEvenWhenVerified()
    {
        var info = Info(0x5158);
        using var pollFake = new TrackingHandle(info, []);
        var outcome = GateEngine.Poll(
            pollFake.Handle, RefOf(info), "gate-active-only", writesEnabled: false, activeAllowed: true);
        Assert.Equal(PollAttempt.NotAttempted, outcome.Attempt);
        Assert.Equal(0, pollFake.Length);

        using var probeFake = new TrackingHandle(info, []);
        var probe = await GateEngine.ProbeAsync(
            probeFake.Handle, writesEnabled: false, activeAllowed: true);
        Assert.Null(probe);
        Assert.Equal(0, probeFake.Length);
    }

    [Fact]
    public void PollDistinguishesBeforeSendFromSentWithoutResponse()
    {
        var info = Info(0x5158);
        using var nonWritable = new MemoryStream(Array.Empty<byte>(), writable: false);
        using var beforeSend = new HidDeviceHandle(info, nonWritable, outputReportId: 2);
        beforeSend.Authorize(_ => true);
        Assert.Equal(PollAttempt.FailedBeforeSend, GateEngine.Poll(
            beforeSend, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: true).Attempt);
        Assert.Equal(0, nonWritable.Length);

        using var eof = new MemoryStream();
        using var broken = new HidDeviceHandle(info, eof, outputReportId: 2);
        broken.Authorize(_ => true);
        Assert.Equal(PollAttempt.TransportUnknown, GateEngine.Poll(
            broken, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: true).Attempt);

        using var silent = new SilentStream();
        using var noResponse = new HidDeviceHandle(info, silent, outputReportId: 2);
        noResponse.Authorize(_ => true);
        Assert.Equal(PollAttempt.NoResponse, GateEngine.Poll(
            noResponse, RefOf(info), "gate-active-only", writesEnabled: true, activeAllowed: true).Attempt);
        Assert.True(silent.Length > 0);
    }

    [Theory]
    [InlineData(0x5158, CapabilityState.Supported)]
    [InlineData(0x5159, CapabilityState.Supported)]
    [InlineData(0x516F, CapabilityState.Unverified)]
    [InlineData(0x5191, CapabilityState.Supported)]
    public void CatalogBatteryRead_ReflectsEvidence(ushort pid, CapabilityState expected)
    {
        var info = Info(pid);
        Assert.Equal(expected, Engine.CapabilityOf(info, DeviceCapability.BatteryRead));
    }

    [Fact]
    public void ExplicitActiveOperation_IsSeparateFromCapability()
    {
        Assert.True(Engine.AllowsActiveOperation(Info(0x5158), ActiveOperation.BatteryRead));
        Assert.False(Engine.AllowsActiveOperation(Info(0x5159), ActiveOperation.BatteryRead));
        Assert.True(Engine.AllowsActiveOperation(Info(0x5191), ActiveOperation.BatteryRead));
        Assert.Equal(CapabilityState.Supported, Engine.CapabilityOf(Info(0x5191), DeviceCapability.ChargingRead));

        Assert.Equal(CapabilityState.Supported,
            Engine.CapabilityOf(Info(0x5159), DeviceCapability.BatteryRead));
        Assert.Equal(CapabilityState.Supported,
            Engine.CapabilityOf(Info(0x5159), DeviceCapability.ChargingRead));
    }

    [Fact]
    public void UnknownActiveOperation_IsRejectedAtLoad()
    {
        var devices = GateDevices.Replace(
            "\"protocol\": \"gate-active-only\",",
            "\"protocol\": \"gate-active-only\", \"activeOperations\": [\"unknownOperation\"],");

        var error = Assert.Throws<InvalidOperationException>(
            () => ProtocolEngine.FromJson(GateProtocols, devices));
        Assert.Contains("activeOperations", error.Message);
    }

    [Fact]
    public async Task Plugin5159Silent_ProbeAndPoll_DoNotWrite()
    {
        var plugin = new BetopPlugin();
        var info = Info(0x5159);

        using var probeFake = new TrackingHandle(info, [], outputReportId: 2);
        Assert.Null(await plugin.ProbeForTestAsync(probeFake.Handle));
        Assert.Equal(0, probeFake.Length);

        using var pollFake = new TrackingHandle(info, [], outputReportId: 2);
        Assert.Null(plugin.PollForTest(pollFake.Handle, "betop-status15"));
        Assert.Equal(0, pollFake.Length);
    }

    [Fact]
    public async Task ShapeFallbackDoesNotInferCharge()
    {
        var plugin = new BetopPlugin();
        using var fake = new TrackingHandle(Info(0x9999), Status15(100, 0x51), outputReportId: 2);
        var probe = await plugin.ProbeForTestAsync(fake.Handle);
        Assert.Equal(100, probe?.Percent);
        Assert.Equal(ChargingState.Unknown, probe?.Charging);
        Assert.Equal(0, fake.Written);
    }

    [Fact]
    public async Task Plugin5159Broadcast_ProbeAndPoll_ParseWithoutWriting()
    {
        var plugin = new BetopPlugin();
        var info = Info(0x5159);

        using var probeFake = new TrackingHandle(info, Status15(93), outputReportId: 2);
        var probe = await plugin.ProbeForTestAsync(probeFake.Handle);
        Assert.Equal(93, probe?.Percent);
        Assert.Equal(ChargingState.Discharging, probe?.Charging);
        Assert.Equal(0, probeFake.Written);

        using var pollFake = new TrackingHandle(info, Status15(93), outputReportId: 2);
        var poll = plugin.PollForTest(pollFake.Handle, "betop-status15");
        Assert.Equal(93, poll?.Percent);
        Assert.Equal(ChargingState.Discharging, poll?.Charging);
        Assert.Equal(0, pollFake.Written);
    }

    [Fact]
    public void Plugin5158_ExplicitPermission_SendsKnownDynamicQuery()
    {
        var info = Info(0x5158);
        using var fake = new TrackingHandle(info, [], outputReportId: 2);

        Assert.Null(new BetopPlugin().PollForTest(fake.Handle, "betop-status15"));

        Assert.Equal(64, fake.Length);
        Assert.Equal(0x02, fake.Bytes[0]);
        Assert.Equal(0x15, fake.Bytes[1]);
    }

    [Fact]
    public void Plugin5158_MissingReportId_DoesNotWrite()
    {
        var info = Info(0x5158);
        using var fake = new TrackingHandle(info, [], outputReportId: null);

        Assert.Null(new BetopPlugin().PollForTest(fake.Handle, "betop-status15"));
        Assert.Equal(0, fake.Length);
    }

    [Theory]
    [InlineData(0x20DD, 0x5190)]
    [InlineData(0x20DD, 0x5191)]
    public void Kp20Eb_OtherIdentitiesDoNotInheritPermission(ushort vid, ushort pid)
    {
        var info = Info(pid, vid, reportId: 2);
        Assert.False(Engine.AllowsActiveOperation(info, ActiveOperation.BatteryRead));
        Assert.Equal(CapabilityState.Unverified, Engine.CapabilityOf(info, DeviceCapability.ChargingRead));
        Assert.False(new BetopPlugin().AllowsRequest(info, ActiveOperation.BatteryRead,
            new HidRequest(HidTransfer.Output, 2, 64, Status15(0, 0))));
    }

    [Theory]
    [InlineData(0x5191, 83, 0x50, ChargingState.Discharging, ConnectionKind.Wireless24G)]
    [InlineData(0x5190, 99, 0x51, ChargingState.Charging, ConnectionKind.Wired)]
    [InlineData(0x5190, 100, 0x51, ChargingState.Charging, ConnectionKind.Wired)]
    public async Task Kp20Eb_SilentInterface_QueriesOnceAndKeepsReportedState(
        ushort pid, byte percent, byte charge, ChargingState state, ConnectionKind connection)
    {
        var plugin = new BetopPlugin();
        var info = Info(pid, reportId: 2);
        Assert.Equal(connection, plugin.ProbeInferredConnection(info));
        Assert.Equal(CapabilityState.Supported, Engine.CapabilityOf(info, DeviceCapability.ChargingRead));
        using var stream = new Kp20Exchange(percent, charge);
        using var handle = new HidDeviceHandle(info, stream, outputReportId: 2);
        handle.AuthorizeRequest((op, request) => op == ActiveOperation.BatteryRead &&
            (request.Kind == HidTransfer.Check || plugin.AllowsRequest(info, op, request)));
        var result = await plugin.ProbeForTestAsync(handle);
        Assert.Equal(Status15(0, 0), stream.ToArray());
        Assert.Equal(percent, result?.Percent);
        Assert.Equal(state, result?.Charging);
    }

    [Theory]
    [InlineData(0x5190)]
    [InlineData(0x5191)]
    public void Kp20Eb_RequiresExactOutputAndVendorCollection(ushort pid)
    {
        var plugin = new BetopPlugin();
        var request = new HidRequest(HidTransfer.Output, 2, 64, Status15(0, 0));
        bool Allowed(HidDeviceInfo info) => plugin.AllowsRequest(info, ActiveOperation.BatteryRead, request);
        Assert.True(Allowed(Info(pid, reportId: 2)));
        Assert.False(Allowed(Info(pid, page: 1, usage: 5, reportId: 2)));
        Assert.False(Allowed(Info(pid)));
        Assert.False(Allowed(Info(pid, reportId: 2, outputLength: 32)));
        var wrongId = Status15(0, 0);
        wrongId[0] = 3;
        Assert.False(plugin.AllowsRequest(Info(pid, reportId: 3), ActiveOperation.BatteryRead,
            request with { Id = 3, Data = wrongId }));
    }

    [Fact]
    public void Kp20Eb_Wired_RejectsWrongPathOrDescriptor()
    {
        var plugin = new BetopPlugin();
        foreach (var info in new[]
        {
            Info(0x5190, reportId: 2, path: @"\\?\HID#{00001812}-VID_20BC&PID_5190"),
            Info(0x5190, reportId: 2, page: 3, usage: 255),
            Info(0x5190, reportId: 2, length: 32),
            Info(0x5190, reportId: 2, outputLength: 32),
            Info(0x5190, reportId: 3),
            Info(0x5190)
        })
        {
            Assert.False(Engine.AllowsActiveOperation(info, ActiveOperation.BatteryRead));
            Assert.Null(plugin.ProbeInferredConnection(info));
        }
    }

    // #166 前六字节补零，#172 按充电日志合成测试帧。收到 OUT 后才交付响应。
    private sealed class Kp20Exchange(byte percent, byte charge) : MemoryStream
    {
        private readonly TaskCompletionSource<bool> _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            await _sent.Task.WaitAsync(token).ConfigureAwait(false);
            var reply = Status15(percent, charge);
            reply[5] = 1;
            reply.CopyTo(buffer, offset);
            return reply.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            Write(buffer, offset, count);
            _sent.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(CapabilityState.Supported, true)]
    [InlineData(CapabilityState.Unverified, false)]
    [InlineData(CapabilityState.Unsupported, false)]
    public void BatteryReadVerified_OnlyAcceptsSupported(CapabilityState state, bool expected)
    {
        var plugin = new CapabilityPlugin { State = state };
        Assert.Equal(expected, plugin.Verified(Info(0x5158)));
    }

    /// <summary>临时文件当输入；写帧会在当前末尾追加，长度变化就是"确实发过帧"。</summary>
    private sealed class TrackingHandle : IDisposable
    {
        private readonly FileStream _stream;
        private readonly long _initialLength;

        public TrackingHandle(HidDeviceInfo info, byte[] initial, byte? outputReportId = null)
        {
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            _stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Read, 0, FileOptions.DeleteOnClose);
            _stream.Write(initial);
            _stream.Flush();
            _initialLength = _stream.Length;
            _stream.Position = 0;
            Handle = new HidDeviceHandle(info, _stream, outputReportId);
            Handle.Authorize(operation => operation == ActiveOperation.BatteryRead);
        }

        public HidDeviceHandle Handle { get; }
        public long Length => _stream.Length;
        public long Written => _stream.Length - _initialLength;
        public byte[] Bytes
        {
            get
            {
                var position = _stream.Position;
                _stream.Position = 0;
                var bytes = new byte[_stream.Length];
                _stream.ReadExactly(bytes);
                _stream.Position = position;
                return bytes;
            }
        }

        public void Dispose() => Handle.Dispose();
    }

    private sealed class SilentStream : MemoryStream
    {
        private readonly TaskCompletionSource<int> _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _pending.Task;

        protected override void Dispose(bool disposing)
        {
            _pending.TrySetCanceled();
            base.Dispose(disposing);
        }
    }

    private sealed class CapabilityPlugin : BatteryPluginBase
    {
        public CapabilityState State { get; set; }
        public bool Verified(HidDeviceInfo info) => BatteryReadVerified(info);

        public override string Name => "GateTest";
        public override string DisplayName => "GateTest";
        public override string DisplayNameEn => "GATETEST";
        public override DeviceKind Kind => DeviceKind.Gamepad;

        protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
            => CapabilitySet.Create([new(DeviceCapability.BatteryRead, State)]);

        protected override bool IsCandidate(HidDeviceInfo info) => false;
        protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
            => null;
        protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;
    }

}
