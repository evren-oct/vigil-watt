using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Ausdom;

/// <summary>
/// 功 能：用只读句柄接收阿斯盾 G04 系列的状态帧。
/// 2026/10/31 22:50:34 Zen
/// 2026/12/26 15:00:00 Codex 复用基类监听，等待首个有效读数后再上线。
/// </summary>
public sealed class AusdomPlugin : BatteryPluginBase
{
    public override string Name => "Ausdom";
    public override string DisplayName => "阿斯盾";
    public override string DisplayNameEn => "AUSDOM";
    public override DeviceKind Kind => DeviceKind.Mouse;
    public override bool SupportsFastDiscovery => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);
    protected override bool WritesEnabled => false;
    protected override bool ProbeWrites => false;
    protected override bool SupportsPassiveListen => true;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };
    protected override HidDeviceHandle OpenDevice(HidDeviceInfo info) => info.OpenRead();
    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => AusdomCodec.Matches(info);
    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.ProductId == current.ProductId &&
           opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => (AusdomCodec.Protocol, null, ChargingState.Unknown);

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev) => null;

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        if (AusdomCodec.TryParse(input) is not { } value) return null;
        // 信息帧中含地址，只记录子类型与电量，不将地址写入日志。
        Log.InfoOnChange($"ausdom:{dev.Handle.SessionId}", $"{value.Percent}",
            $"阿斯盾 电量={value.Percent}% 原始帧头={Log.Hex(input[..2])}");
        return (value.Percent, value.Charging, false);
    }

    protected override string BuildDisplayName(HidDeviceInfo info)
        => $"{DisplayName} {AusdomCodec.Model(info.ProductId)}";
}
