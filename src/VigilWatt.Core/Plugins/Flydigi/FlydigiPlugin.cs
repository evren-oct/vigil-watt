using Report = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Flydigi;

/// <summary>
/// 功 能： 飞智 APEX5 / APEX6 2.4G 接收器电量插件（NewXInput 心跳）。
/// 2026/10/22 21:50:00 xliu
/// 字节表、证据链与未验证项见 docs/hardware/brands/flydigi.md。
/// </summary>
public sealed class FlydigiPlugin : BatteryPluginBase
{
    private const string ProtocolName = "flydigi-newxinput";

    public override string Name => "Flydigi";
    public override string DisplayName => "飞智";
    public override string DisplayNameEn => "FLYDIGI";
    public override DeviceKind Kind => DeviceKind.Gamepad;

    /// <summary>仅 APEX5 对已发送的查询按轮记账，APEX6 未验证离线语义。</summary>
    protected override OfflinePolicy Offline { get; } = new() { Silence = TimeSpan.Zero, CountPollFailures = false };

    /// <summary>开机就在充电时探测不到电量（档位被 0x11 顶替），此时设备仍算在线，界面显示 —。</summary>
    protected override bool NullPercentMeansOffline => false;

    /// <summary>必须小于 60 秒轮询周期，否则冷却相位让重试间隔翻倍（见基类注释）。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(30);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info) && r.IsOutput(FlydigiCodec.CreateHeartbeat(info.OutputReportId ?? FlydigiCodec.FallbackWriteReportId, info.OutputReportLength));

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info)
        => FlydigiCodec.Matches(info);

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.ProductId == current.ProductId && opened.Product == current.Product && opened.Version == current.Version
            && opened.OutputReportId == current.OutputReportId && opened.SerialNumber == current.SerialNumber;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        if (!WritesEnabled) return null;
        var read = Query(handle, TimeSpan.FromSeconds(2), out _);
        if (!read.HasValue) return null;
        return (ProtocolName, read.Value.Percent, MapCharging(read.Value, handle.Info.ProductId));
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;

        var read = Query(dev.Handle, TimeSpan.FromSeconds(1.5), out bool exhausted);
        if (!read.HasValue)
        {
            // APEX6 的休眠与离线行为尚未核实，不继承 APEX5 的离线判据。
            if (exhausted && dev.Handle.Info.ProductId == FlydigiCodec.Apex5DonglePid) ReportQueryFailure(dev, requestOffline: false);
            return null;
        }
        ReportPollAnswered(dev);

        // 充电时设备用 0x11 顶替了档位，真实电量无从得知：沿用上次采信值，只把状态改成充电中。
        // 还没有基准（刚启动就在充电）时返回 null，界面显示 —，设备仍算在线。
        if (read.Value.IsCharging && read.Value.Percent == null)
        {
            int last = dev.Filter.LastAcceptedPercent;
            return (last >= 0 ? last : null, ChargingState.Charging);
        }

        return (read.Value.Percent, MapCharging(read.Value, dev.Handle.Info.ProductId));
    }

    private static ChargingState MapCharging(FlydigiCodec.Status status, ushort pid)
        => pid == FlydigiCodec.Apex6DonglePid
            ? ChargingStateMap.FromChargingFlag(status.IsCharging, status.Percent ?? 0)
            : status.IsCharging ? ChargingState.Charging : ChargingState.Discharging;

    /// <summary>发一条心跳并等应答；窗口内收到可解析帧即返回。</summary>
    private static FlydigiCodec.Status? Query(HidDeviceHandle handle, TimeSpan window, out bool exhausted)
    {
        exhausted = false;
        var info = handle.Info;
        if (!FlydigiCodec.Matches(info)) return null;
        int length = info.OutputReportLength;
        var id = handle.GetOutputReportId();
        if (info.ProductId == FlydigiCodec.Apex6DonglePid &&
            (id is not byte current || current != info.OutputReportId ||
             !handle.HasReport(Report.HidP_Output, current, length) ||
             !handle.HasReport(Report.HidP_Input, current, length))) return null;
        byte reportId = id ?? FlydigiCodec.FallbackWriteReportId;

        var frame = FlydigiCodec.CreateHeartbeat(reportId, length);
        // 这台 dongle 的 WriteFile 路径可用（贡献者实测），不像 ATK 那台必须走 HidD_SetOutputReport
        if (!handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead, quiet: true))
        {
            Log.Debug($"飞智 心跳写失败（report_id=0x{reportId:X2} len={length}）: {handle.Info.DevicePath}");
            return null;
        }

        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            var (input, timeout) = handle.ReadInputResultAsync(TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult();
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (input == null && !timeout) return null;
            if (input == null || !FlydigiCodec.TryParseInput(input, info, out var status)) continue;
            Log.InfoOnChange($"flydigi:{handle.SessionId}", $"{status.RawLevel}",
                $"飞智 心跳电量={status.Percent}% 充电={status.IsCharging} 原始={Log.Hex(input)}");
            return status;
        }
        exhausted = handle.IsOperationAllowed(ActiveOperation.BatteryRead);
        return null;
    }
}
