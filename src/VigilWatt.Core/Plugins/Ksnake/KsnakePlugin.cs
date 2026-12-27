using System.Diagnostics;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Utils;
using Report = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;

namespace VigilWatt.Core.Plugins.Ksnake;

/// <summary>
/// 功 能：仅在用户启用蝰蛇后，向 X11 接收器的命令集合读取电量。
/// 2026/12/26 15:00:00 Codex，依据 CCUTlsj 的 PR #108。
/// </summary>
public sealed class KsnakePlugin : BatteryPluginBase
{
    public override string Name => "Ksnake";
    public override string DisplayName => "蝰蛇";
    public override string DisplayNameEn => "K-snake";
    public override DeviceKind Kind => DeviceKind.Mouse;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };
    protected override bool IsCandidate(HidDeviceInfo info) => KsnakeX11Codec.Matches(info);
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => r.IsOutput(MchoseGmouseCodec.CreateQuery());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);
    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => WritesEnabled && Query(handle, out _) is { } reading
            ? (KsnakeX11Codec.Protocol, reading.Percent, reading.Charging) : null;

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var reading = Query(dev.Handle, out bool sent);
        if (reading.HasValue) ReportPollAnswered(dev);
        else if (sent) ReportQueryFailure(dev, requestOffline: false);
        return reading;
    }

    private static (int? Percent, ChargingState Charging)? Query(HidDeviceHandle handle, out bool sent)
    {
        sent = false;
        if (!KsnakeX11Codec.Matches(handle.Info)) return null;
        var frame = MchoseGmouseCodec.CreateQuery();
        if (frame.Length != MchoseGmouseCodec.FrameLength || frame[0] != 0 ||
            !handle.HasReport(Report.HidP_Output, frame[0], frame.Length) ||
            !handle.HasReport(Report.HidP_Input, frame[0], frame.Length) ||
            !handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead)) return null;
        sent = true;
        var elapsed = Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(KsnakeX11Codec.Spec.WindowMs);
        while (!handle.IsDisposed && handle.IsOperationAllowed(ActiveOperation.BatteryRead))
        {
            var remaining = window - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero || handle.ReadInput(remaining) is not { } input) break;
            if (KsnakeX11Codec.Decode(input) is not { } reading) continue;
            Log.InfoOnChange($"ksnake:{handle.SessionId}", $"{reading.Percent}:{reading.Charging}",
                $"蝰蛇 X11 电量={reading.Percent}% 充电={reading.Charging} 原始={Log.Hex(input)}");
            return (reading.Percent, reading.Charging);
        }
        return null;
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => KsnakeX11Codec.Model;
}
