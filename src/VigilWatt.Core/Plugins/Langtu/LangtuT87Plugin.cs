using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;
using Report = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;

namespace VigilWatt.Core.Plugins.Langtu;

/// <summary>
/// 功 能：狼途 T87 单次读取接收器首包的电量与充电位。
/// 2026/11/17 16:40:00 meish
/// 与被动的 T98 共用开关，独立认领。见 docs/hardware/devices/langtu.md §4。
/// </summary>
public sealed class LangtuT87Plugin : BatteryPluginBase
{
    public override string Name => "Langtu";
    public override string DisplayName => "狼途";
    public override string DisplayNameEn => "LANGTU";
    public override DeviceKind Kind => DeviceKind.Keyboard;
    protected override string ClaimId => "Langtu#T87";
    protected override bool ProbeWrites => true;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => AllowsActiveOperation(info, operation) && r.Length == info.OutputReportLength
            && r.IsOutput(LangtuT87Codec.BuildInfoRequest());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => LangtuT87Codec.Matches(info);
    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => WritesEnabled && Query(handle) is { } reading
            ? (LangtuT87Codec.Protocol, reading.Percent, reading.Charging) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
        => CanWrite(dev) ? Query(dev.Handle) : null;

    internal static (int? Percent, ChargingState Charging)? Query(HidDeviceHandle handle)
    {
        if (!LangtuT87Codec.Matches(handle.Info)) return null;
        var frame = LangtuT87Codec.BuildInfoRequest();
        if (!handle.HasReport(Report.HidP_Output, frame[0], frame.Length) ||
            !handle.HasReport(Report.HidP_Input, frame[0], frame.Length) ||
            !handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead)) return null;
        for (int i = 0; i < 6 && !handle.IsDisposed; i++)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(100));
            if (input == null || LangtuT87Codec.Decode(input) is not { } reading) continue;
            Log.InfoOnChange($"t87:{handle.SessionId}", $"{reading.Percent}:{reading.Charging}",
                $"狼途 T87 电量={reading.Percent}% 充电={reading.Charging} 原始={Log.Hex(input)}");
            return reading;
        }
        return null;
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => "狼途 T87";
}
