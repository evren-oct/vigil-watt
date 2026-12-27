using System.Text.Json;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.AttackShark;

/// <summary>
/// 功 能： 被动识别鲨鱼鼠标状态，未收到有效帧时不认领。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class AttackSharkPlugin : BatteryPluginBase
{
    public override string Name => "AttackShark";
    public override string DisplayName => "鲨鱼";
    public override string DisplayNameEn => "AttackShark";
    public override DeviceKind Kind => DeviceKind.Mouse;
    protected override bool WritesEnabled => false;
    protected override bool ProbeWrites => false;
    protected override bool SupportsPassiveListen => true;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => false;

    internal static ProtocolEngine CreateReader()
    {
        var engine = ProtocolEngine.Load(
            "VigilWatt.Core.Plugins.AttackShark.specs.attackshark.protocols.json",
            "VigilWatt.Core.Plugins.AttackShark.attackshark-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    private static readonly JsonElement Events = LoadEvents();

    private static JsonElement LoadEvents()
    {
        using var stream = typeof(AttackSharkPlugin).Assembly.GetManifestResourceStream(
            "VigilWatt.Core.Plugins.AttackShark.attackshark-catalog.json")!;
        using var doc = JsonDocument.Parse(stream);
        return doc.RootElement.GetProperty("receiverEvents").Clone();
    }

    internal int? ReadStage(byte[] input)
    {
        var spec = _mouse.SpecOf(Events.GetProperty("stageSpec").GetString()!);
        if (spec?.Passive is not { } frame) return null;
        return FrameReader.Read(frame, input)?.Pointer.DpiLevel.Value;
    }

    // 只有已知异型号的有效电量事件才触发重探，损坏的帧不构成换绑证据。
    internal bool ChangedModel(byte[] input)
    {
        foreach (var key in Events.GetProperty("identityGuards").EnumerateArray())
        {
            if (_mouse.SpecOf(key.GetString()!) is { Implementation: SpecImplementation.None } guard
                && ReadStatus(guard, input) is { Percent: not null }) return true;
        }
        return false;
    }

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        if (dev.NeedsReprobe || WritesRevoked || !IsCurrentStatus(dev.Status)) return null;
        if (ChangedModel(input))
        {
            RequestReprobe(dev);
            return null;
        }
        if (ReadStage(input) is int stage)
        {
            VigilWatt.Core.Utils.Log.Info($"X11 物理档位 {stage} 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
            SetPointerTelemetry(dev, new PointerTelemetry
            {
                DpiLevel = TelemetryValue<int>.Reported(stage, DateTimeOffset.Now),
            });
            return null;
        }
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value
            || value.Charging == ChargingState.Unknown) return null;
        if (VigilWatt.Core.Utils.Log.IsEnabled(VigilWatt.Core.Utils.LogLevel.Debug))
            VigilWatt.Core.Utils.Log.Debug($"{Name} 电量 {level}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
        return (level, value.Charging, false);
    }

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => MatchesMouse(info);
    protected override string BuildDisplayName(HidDeviceInfo info) =>
        _mouse.DisplayNameOf(info) ?? base.BuildDisplayName(info);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    internal static FrameReading? ReadStatus(ProtocolSpec spec, byte[] frame)
    {
        var reading = FrameReader.Read(spec.Passive!, frame);
        return reading?.Charging == ChargingState.Unknown ? null : reading;
    }

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        if (!MatchesMouse(handle.Info) || _mouse.Resolve(handle.Info) is not { } spec) return null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < spec.ProbeWindowMs)
        {
            var remaining = TimeSpan.FromMilliseconds(spec.ProbeWindowMs) - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(remaining).ConfigureAwait(false);
            if (input is null) break;
            if (ReadStatus(spec, input) is not { } reading) continue;
            VigilWatt.Core.Utils.Log.Debug($"X11 电量 {reading.Percent}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
            return (spec.Name, reading.Percent, reading.Charging);
        }
        return null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input) => ReadMouse(dev, input);

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }
}
