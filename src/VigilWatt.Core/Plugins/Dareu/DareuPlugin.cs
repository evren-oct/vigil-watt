using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Protocol;

namespace VigilWatt.Core.Plugins.Dareu;

/// <summary>
/// 功 能： 被动识别达尔优鼠标状态，未收到有效帧时不认领。
/// 2026/12/26 23:20:00 Codex
/// </summary>
public sealed class DareuPlugin : BatteryPluginBase
{
    public override string Name => "Dareu";
    public override string DisplayName => "达尔优";
    public override string DisplayNameEn => "Dareu";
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
            "VigilWatt.Core.Plugins.Dareu.specs.dareu.protocols.json",
            "VigilWatt.Core.Plugins.Dareu.dareu-catalog.json");
        engine.AllowShapeFallback = false;
        return engine;
    }

    private readonly ProtocolEngine _mouse = CreateReader();

    internal bool MatchesMouse(HidDeviceInfo info) =>
        info.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
        && _mouse.Matches(info);

    private (int? Percent, ChargingState Charging, bool Offline)? ReadMouse(TrackedDevice dev, byte[] input)
    {
        var id = new DeviceRef(dev.Status.Id, dev.Info.DevicePath, dev.Info.VendorId, dev.Info.ProductId);
        if (_mouse.Parse(id, dev.Protocol, input) is not { Percent: int level } value) return null;
        if (VigilWatt.Core.Utils.Log.IsEnabled(VigilWatt.Core.Utils.LogLevel.Debug))
            VigilWatt.Core.Utils.Log.Debug($"{Name} 电量 {level}% 原始={VigilWatt.Core.Utils.Log.Hex(input)}");
        return (level, value.Charging, false);
    }

    internal bool HasService(HidDeviceInfo command, IReadOnlyList<HidDeviceInfo> devices)
    {
        if (!MatchesMouse(command) || string.IsNullOrWhiteSpace(command.SerialNumber)) return false;
        var service = _mouse.SpecOf("jm-service")!.Interface;
        return devices.Any(other => other.VendorId == command.VendorId
            && other.ProductId == command.ProductId && other.SerialNumber == command.SerialNumber
            && other.DevicePath.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)
            && service.Matches(other));
    }

    public override Task<IReadOnlyList<DeviceStatus>> AttachAsync(
        IReadOnlyList<HidDeviceInfo> availableDevices, DeviceClaimRegistry claims, bool reconcile = true)
    {
        var verified = availableDevices.Where(info => HasService(info, availableDevices)).ToArray();
        _mouse.Prune(verified);
        return base.AttachAsync(verified, claims, reconcile);
    }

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

    public override void Detach()
    {
        base.Detach();
        _mouse.Reset();
    }
}
