using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能：瓦尔基里 VK99 电量查询——官方驱动布防帧抓包证实：电池数据是 15 秒一拍的查询-应答
/// （查询帧 = GANSS 同族 <c>00 20 01 00 … 21</c>，ep 0x05 中断 OUT；应答经 ep 0x85 中断 IN 返回，
/// 头 <c>00 20 01 00</c>、[4]=电量），不存在自发推送流。驱动重启键盘后布防清零、杀驱动即停，
/// 本插件以同款帧主动轮询复刻：15 秒发现节拍 + 60 秒主轮询都发查询，键盘唤醒后 15 秒内上线。
/// 2026/10/25 12:00:00 xliu
/// 2026/12/26 Codex 首包交给后台监听。
/// 2026/12/30 改查询型：USBPcap 抓包证实驱动机制（查询-应答、无自发推送），帧来自官方驱动抓包。
/// </summary>
public sealed class ValkyriePlugin : BatteryPluginBase
{
    public override string Name => "Valkyrie";
    public override string DisplayName => "瓦尔基里";
    public override string DisplayNameEn => "VALKYRIE";
    public override DeviceKind Kind => DeviceKind.Keyboard;
    public override bool SupportsFastDiscovery => true;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);
    protected override bool SupportsPassiveListen => false;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    /// <summary>读写都要打开句柄（OpenRead 只读句柄无法发查询帧），并在新 HID 安全架构下先授权。</summary>
    protected override HidDeviceHandle OpenDevice(HidDeviceInfo info)
    {
        var handle = info.Open();
        handle.Authorize(op => op is ActiveOperation.DiscoveryProbe or ActiveOperation.BatteryRead);
        return handle;
    }

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info)
        => ValkyrieCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.Product, info.UsagePage,
            info.Usage, info.InputReportLength, info.OutputReportLength, info.OutputReportId);

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    /// <summary>探测 = 发一帧查询并收应答：键盘醒着即认领（带电量），睡着则空手进冷却，15 秒后再试。</summary>
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        var read = Query(handle, ActiveOperation.DiscoveryProbe);
        return read.HasValue ? ("vk99-query", read.Value.Percent, read.Value.Charging) : null;
    }

    /// <summary>主轮询同样发查询：键盘睡着时无应答，连续 3 轮转离线（佩戴/敲击后 15 秒发现节拍自动唤醒）。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var read = Query(dev.Handle, ActiveOperation.BatteryRead);
        if (!read.HasValue)
        {
            ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return read;
    }

    /// <summary>
    /// 一次查询-应答：两段式写入（中断 OUT 管道优先，失败仅记"本次未发出"；控制传输 SET_REPORT
    /// 只在提交前失败时回退——一旦超时/异常，句柄会话会标为未知并隔离，见 HidWriteOutcome）
    /// → 等 100ms → 循环 GET_REPORT 收应答，去重回显，1 秒窗口。
    /// </summary>
    private (int? Percent, ChargingState Charging)? Query(HidDeviceHandle handle, ActiveOperation operation)
    {
        var frame = GanssCodec.CreateQuery();
        var write = handle.WriteOutputDetailed(frame, TimeSpan.FromMilliseconds(500), operation, quiet: true);
        if (!write.Completed && write.Outcome == HidWriteOutcome.FailedBeforeSend
            && !handle.SendOutputReport(frame, operation))
            return null;

        Thread.Sleep(100);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        byte[]? last = null;
        while (DateTime.UtcNow < deadline)
        {
            var report = handle.GetInputReport(0, operation);
            if (report == null)
            {
                Thread.Sleep(50);
                continue;
            }
            if (last != null && report.AsSpan().SequenceEqual(last))
            {
                Thread.Sleep(50);
                continue;
            }
            last = report;
            if (GanssCodec.TryParse(report, out int percent))
                return (percent, ChargingState.Unknown);
        }
        return null;
    }

    protected override string BuildDisplayName(HidDeviceInfo info) => "瓦尔基里 VK99";
}
