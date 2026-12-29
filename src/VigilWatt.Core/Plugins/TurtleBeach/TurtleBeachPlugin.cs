using System.Diagnostics;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.TurtleBeach;

/// <summary>
/// 功 能： 乌龟海岸 Stealth 600X Gen 3（Stealth 600 MAX）2.4G 耳机电量插件 —— RACE-over-HID 查询型。
/// 2026/10/25 03:30:00 xliu
/// 接收器（10F5:2275）厂商集合 0xFF13/0x0001（62 字节，出 ID 6 / 入 ID 7）：
/// 无中断输出端点、应答只走 GET_REPORT 控制传输（中断管道真机实测永远静默），
/// 读写走控制传输（<c>SendOutputReport</c> / <c>GetInputReport</c>）；句柄需先 <c>Authorize</c> 授权
/// （DiscoveryProbe/BatteryRead，随插件开关联动——新 HID 安全架构下未授权句柄的主动操作一律静默失败）。
/// 协议细节与真机验证见 docs/hardware/turtlebeach.md。
/// </summary>
public sealed class TurtleBeachPlugin : BatteryPluginBase
{
    public override string Name => "TurtleBeach";
    public override string DisplayName => "乌龟海岸";
    public override string DisplayNameEn => "TURTLE BEACH";
    public override DeviceKind Kind => DeviceKind.Headset;

    /// <summary>查询失败后 10 秒内不再试。不进 15 秒发现节拍，写入只跟 60 秒主轮询（GANSS 同款约束）。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    /// <summary>轮询失败记账交给插件自己：null 也可能是"没开写入"，只有发出过帧才知道该不该算失败。</summary>
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    /// <summary>SGSI 消息计数器：真机实测 0 被静默丢弃，从 1 起每发一帧递增（Neap 的 NextCounter 同款约定）。</summary>
    private ushort _counter = 1;

    /// <summary>累积应答流的上限：长 JSON 拆多份报告续传，异常态下防止无界增长（Neap 取 8192，同款）。</summary>
    private const int AccumulateLimit = 8192;

    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (TurtleBeachCodec.IsSupportedInterface(info.VendorId, info.ProductId,
                info.UsagePage, info.Usage, info.InputReportLength, info.OutputReportLength,
                info.OutputReportId))
            return true;

        if (info.VendorId == TurtleBeachCodec.VendorId)
            Log.InfoThrottled($"turtlebeach-nomatch:{info.DevicePath}",
                $"乌龟海岸 接口判据不符，未认领: {info} path={info.DevicePath}", TimeSpan.FromMinutes(10));
        return false;
    }

    // 基类只走 ProbeAsync（本类已覆写）；保留转接，万一将来改回同步探测路径也不会失效。
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        // 新 HID 安全架构：句柄必须先授权，主动操作才会放行（Logitech HidppIO 同款范式）。
        // 授权范围 = 本插件需要的两类操作，且受插件开关门控——关开关即纯不可用（本设备无被动流）。
        handle.Authorize(operation =>
            operation is ActiveOperation.DiscoveryProbe or ActiveOperation.BatteryRead && WritesEnabled);
        var read = await QueryAsync(handle, ActiveOperation.DiscoveryProbe).ConfigureAwait(false);
        return read.HasValue ? ("race-sgsi", read.Value.Percent, read.Value.Charging) : null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var read = QueryAsync(dev.Handle, ActiveOperation.BatteryRead).GetAwaiter().GetResult();
        if (!read.HasValue)
        {
            ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return read;
    }

    /// <summary>
    /// 一次 SGSI 问答：两段式写入（中断 OUT 管道优先，失败仅记"本次未发出"；控制传输 SET_REPORT
    /// 只在提交前失败时回退——一旦超时/异常，句柄会话会标为未知并隔离，见 HidWriteOutcome）
    /// → 等 100ms → 紧循环 GET_REPORT 收碎片，累积到能解析出 0x240 电量为止；
    /// 窗口 1.2 秒（Neap 实测单次读约 100ms、整类 1.2s）。无新数据时设备回显上一份报告，按相同即跳过去重。
    /// </summary>
    private async Task<(int Percent, ChargingState Charging)?> QueryAsync(
        HidDeviceHandle handle, ActiveOperation operation)
    {
        // 写点再次校验开关与完整接口判据（GANSS 同款纵深防御）
        if (!WritesEnabled || !IsCandidate(handle.Info)) return null;

        ushort counter = _counter;
        _counter = (ushort)(_counter == ushort.MaxValue ? 1 : _counter + 1);
        var frame = TurtleBeachCodec.BuildSgsi(counter);
        var write = handle.WriteOutputDetailed(frame, TimeSpan.FromMilliseconds(500), operation, quiet: true);
        if (!write.Completed && write.Outcome == HidWriteOutcome.FailedBeforeSend
            && !handle.SendOutputReport(frame, operation))
        {
            Log.Warn("乌龟海岸 SGSI 写入失败（中断 OUT 与控制传输均未送达）");
            return null;
        }

        await Task.Delay(100).ConfigureAwait(false);

        var acc = new MemoryStream();
        byte[]? last = null;
        var elapsed = Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(1200);
        while (elapsed.Elapsed < window)
        {
            var report = await Task.Run(() => handle.GetInputReport(TurtleBeachCodec.InReportId, ActiveOperation.BatteryRead))
                .ConfigureAwait(false);
            if (report == null) break;
            if (last != null && report.AsSpan().SequenceEqual(last)) continue;
            last = report;

            // async 方法里不能持有 span 局部量，62 字节的拷贝无所谓
            var payload = TurtleBeachCodec.PayloadOf(report).ToArray();
            if (payload.Length == 0) continue;
            if (acc.Length + payload.Length > AccumulateLimit) break;
            acc.Write(payload);

            var buffer = acc.ToArray();
            if (TurtleBeachCodec.TryParseBattery(buffer, out int percent, out bool charging))
            {
                Log.Info($"乌龟海岸 SGSI 电量: {percent}% 充电标志={(charging ? 1 : 0)} " +
                         $"累积{buffer.Length}字节 应答尾={Log.Hex(buffer[^Math.Min(24, buffer.Length)..])}");
                return (percent, ChargingStateMap.FromChargingFlag(charging, percent));
            }
        }
        if (Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"乌龟海岸 SGSI 未解析出电量，窗口内累积 {acc.Length} 字节");
        return null;
    }

    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrEmpty(info.Product) ? $"乌龟海岸 ({info.VidPid})" : info.Product;
}
