using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能：只监听瓦尔基里 VK99 的电量推送，复用同族报文校验。
/// 2026/10/25 12:00:00 xliu
/// 2026/12/26 15:00:00 Codex 首包交给后台监听，避免阻塞其它设备发现。
/// </summary>
public sealed class ValkyriePlugin : BatteryPluginBase
{
    public override string Name => "Valkyrie";
    public override string DisplayName => "瓦尔基里";
    public override string DisplayNameEn => "VALKYRIE";
    public override DeviceKind Kind => DeviceKind.Keyboard;
    public override bool SupportsFastDiscovery => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);
    protected override bool WritesEnabled => false;
    protected override bool ProbeWrites => false;
    protected override bool SupportsPassiveListen => true;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };
    protected override HidDeviceHandle OpenDevice(HidDeviceInfo info) => info.OpenRead();

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info)
        => ValkyrieCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.Product, info.UsagePage,
            info.Usage, info.InputReportLength, info.OutputReportLength, info.OutputReportId);

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ("vk99-push", null, ChargingState.Unknown);

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (!GanssCodec.TryParse(input, out int percent)) return null;
        Log.InfoOnChange($"valkyrie:{dev.Handle.SessionId}", $"{percent}",
            $"瓦尔基里 电量={percent}% 原始={Log.Hex(input)}");
        return (percent, ChargingState.Unknown, false);
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => "瓦尔基里 VK99";
}
