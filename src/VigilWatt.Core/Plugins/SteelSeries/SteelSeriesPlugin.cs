using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.SteelSeries;

/// <summary>
/// 功 能： 被动识别赛睿鼠标状态，未收到有效帧时不认领。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class SteelSeriesPlugin : BatteryPluginBase
{
    public override string Name => "SteelSeries";
    public override string DisplayName => "赛睿";
    public override string DisplayNameEn => "SteelSeries";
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
            "VigilWatt.Core.Plugins.SteelSeries.specs.steelseries.protocols.json",
            "VigilWatt.Core.Plugins.SteelSeries.steelseries-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    // 一基电量码的首档是有效的空电量，非法码已由规格拦截。
    protected override int MinValidPercent(HidDeviceInfo info) => MinimumFor(info);

    internal int MinimumFor(HidDeviceInfo info) =>
        MatchesMouse(info) && _mouse.Resolve(info)?.Passive is { } frame
            ? frame.MinPercent : base.MinValidPercent(info);

    public override Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        _mouse.Prune(availableDevices);
        return base.AttachAsync(availableDevices, claims, reconcile);
    }

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        if (WritesRevoked || dev.NeedsReprobe || dev.Handle.IsDisposed || !IsCurrentStatus(dev.Status))
            return null;
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value) return null;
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

    protected override Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(HidDeviceHandle handle)
        => _mouse.ProbeAsync(handle, writesEnabled: false);

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input) => ReadMouse(dev, input);
}
