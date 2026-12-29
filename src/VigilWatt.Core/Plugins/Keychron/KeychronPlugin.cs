using System.Runtime.CompilerServices;
using VigilWatt.Core.Utils;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Keychron;

/// <summary>
/// 功 能： 被动识别渴创鼠标状态，未收到有效帧时不认领。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class KeychronPlugin : BatteryPluginBase
{
    public override string Name => "Keychron";
    public override string DisplayName => "渴创";
    public override string DisplayNameEn => "Keychron";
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
            "VigilWatt.Core.Plugins.Keychron.specs.keychron.protocols.json",
            "VigilWatt.Core.Plugins.Keychron.keychron-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    // 同一路径重新枚举时必须从空上下文开始，不能沿用上一句柄的工作模式。
    private readonly ConditionalWeakTable<HidDeviceHandle, LauncherSession> _sessions = new();

    protected override void FillIdentitySnapshot(DeviceStatus status, HidDeviceHandle handle)
    {
        if (!WritesRevoked && !handle.IsDisposed && status.SessionId == handle.SessionId
            && _sessions.TryGetValue(handle, out var session))
            status.Pointer = session.InitialPointer;
    }

    private static FrameReading? Receive(LauncherSession session, byte[] input, bool probing)
    {
        var reading = session.Accept(input, Environment.TickCount64, DateTimeOffset.Now, probing);
        if (reading.HasValue && Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"Keychron M6 被动报告 原始={Log.Hex(input)}");
        return reading;
    }

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => MatchesMouse(info);
    protected override string BuildDisplayName(HidDeviceInfo info) =>
        _mouse.DisplayNameOf(info) ?? base.BuildDisplayName(info);

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        if (!MatchesMouse(handle.Info) || _mouse.Resolve(handle.Info) is not { } spec
            || spec.CodeFamily != nameof(LauncherSession)) return null;
        var session = new LauncherSession(handle.Info, spec);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!WritesRevoked && !handle.IsDisposed)
        {
            var remaining = TimeSpan.FromMilliseconds(spec.ProbeWindowMs) - clock.Elapsed;
            if (remaining <= TimeSpan.Zero) return null;
            var input = await handle.ReadInputAsync(remaining).ConfigureAwait(false);
            if (input is null || WritesRevoked || handle.IsDisposed) return null;
            var reading = Receive(session, input, true);
            if (session.IdentityChanged) return null;
            if (reading is not { } value) continue;
            _sessions.Add(handle, session);
            return (spec.Name, value.Percent, value.Charging);
        }
        return null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (WritesRevoked || dev.NeedsReprobe || dev.Handle.IsDisposed || !IsCurrentStatus(dev.Status)
            || !_sessions.TryGetValue(dev.Handle, out var session)) return null;
        var reading = Receive(session, input, false);
        if (session.IdentityChanged)
        {
            RequestReprobe(dev);
            return null;
        }
        if (reading is not { } value || WritesRevoked || !IsCurrentStatus(dev.Status)) return null;
        if (SetPointerTelemetry(dev, value.Pointer))
            Log.Info($"Keychron M6 档位 {value.Pointer.DpiLevel.Value} DPI {value.Pointer.DpiX.Value} " +
                $"回报率设置 {value.Pointer.ReportRateSettingHz.Value} Hz 原始={Log.Hex(input)}");
        return (value.Percent, value.Charging, false);
    }

    public override void Detach()
    {
        base.Detach();
        _sessions.Clear();
    }
}
