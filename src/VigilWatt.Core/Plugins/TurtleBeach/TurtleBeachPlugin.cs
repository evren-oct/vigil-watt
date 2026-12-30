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
/// 应答只走 GET_REPORT 控制传输（中断管道真机实测永远静默，读用 <c>GetInputReport</c>）；写入先走 <c>WriteOutput</c>
/// （真机验证可得到应答），只有提交前失败才回退 <c>SendOutputReport</c>——控制传输超时会隔离句柄会话，不放第一位。
/// 主机主动操作一律经基类 <c>AuthorizeHandle</c> 安装的策略放行，默认**全部拒绝**（<c>AllowsActiveOperation => false</c>）；
/// 本类覆写 <see cref="AllowsActiveOperation"/> / <see cref="AllowsRequest"/>，只放行 BatteryRead/DiscoveryProbe 下的
/// SGSI 查询帧与 7 号输入报告的 GET_REPORT。2026/12/30 之前靠 ProbeAsync 里临时 <c>Authorize</c> 探测一次，
/// 认领后策略即被基类换回默认 → 60 秒轮询每轮都"没发帧"却记成失败，熔断 100 余次、电量永不刷新。
/// 协议细节与真机验证见 docs/hardware/brands/turtlebeach.md。
/// </summary>
public sealed class TurtleBeachPlugin : BatteryPluginBase
{
    public override string Name => "TurtleBeach";
    public override string DisplayName => "乌龟海岸";
    public override string DisplayNameEn => "TURTLE BEACH";
    public override DeviceKind Kind => DeviceKind.Headset;

    /// <summary>要写帧的插件进 15 秒发现节拍走这条：耳机关机后再开，最多 15 秒进列表而不是等 60 秒主轮询。
    /// 写入频率由 <see cref="ProbeCooldown"/> 兜住：耳机关着时最坏 1 帧/15 秒，认领后 Attach 零写入。</summary>
    public override bool SupportsDiscoveryProbe => true;

    /// <summary>查询失败后 10 秒内不再试（小于 15 秒节拍，每一拍都允许重探）。</summary>
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    /// <summary>熔断期半开探活：耳机关机是常态，每关一次就顶高一档退避，开机时正好撞在 4~5 分钟的退避里。
    /// 30 秒 = 每 30 秒允许一帧探活，失败不记账；一应答就由 <c>ReportPollAnswered</c> 清零档位（ATK 同款）。</summary>
    protected override TimeSpan BreakerProbeInterval => TimeSpan.FromSeconds(30);

    /// <summary>轮询失败记账交给插件自己：null 也可能是"没开写入 / 许可被拒"，只有发出过帧才知道该不该算失败。</summary>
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

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation is ActiveOperation.BatteryRead or ActiveOperation.DiscoveryProbe && IsCandidate(info);

    /// <summary>认领的是随机附带的 USB 2.4G 接收器的厂商集合（Neap 目录里有线连接走另一 PID）：按结构推断 2.4G，
    /// 来源记 <see cref="TelemetrySource.Inferred"/>——SGSI 应答里没有已验证的链路字段。</summary>
    protected override TelemetryValue<ConnectionKind> ConnectionOfProbe(HidDeviceInfo info)
        => IsCandidate(info)
            ? TelemetryValue<ConnectionKind>.Inferred(ConnectionKind.Wireless24G, DateTimeOffset.Now)
            : TelemetryValue<ConnectionKind>.Unknown;

    internal TelemetryValue<ConnectionKind> ConnectionForTest(HidDeviceInfo info) => ConnectionOfProbe(info);

    /// <summary>
    /// 本句柄只许两类请求：出——本协议的 SGSI 查询帧（中断 OUT，或其提交前失败后的 SET_REPORT 控制传输回退）；
    /// 入——仅 7 号输入报告、整报长度的 GET_REPORT（应答不走中断管道；基类默认拒绝 GetInput，这里显式放行）。
    /// </summary>
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
    {
        if (!AllowsActiveOperation(info, operation)) return false;
        if (r.Kind == HidTransfer.Check) return true;
        if (r.Kind == HidTransfer.GetInput)
            return r.Id == TurtleBeachCodec.InReportId && r.Length == info.InputReportLength;
        return r.Length == info.OutputReportLength && TurtleBeachCodec.IsSgsiQuery(r.Data.Span);
    }

    // 基类只走 ProbeAsync（本类已覆写）；保留转接，万一将来改回同步探测路径也不会失效。
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        var read = await QueryAsync(handle, ActiveOperation.DiscoveryProbe).ConfigureAwait(false);
        return read.HasValue ? ("race-sgsi", read.Value.Percent, read.Value.Charging) : null;
    }

    internal Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeForTestAsync(
        HidDeviceHandle handle) => ProbeAsync(handle);

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var read = QueryAsync(dev.Handle, ActiveOperation.BatteryRead).GetAwaiter().GetResult();
        if (!read.HasValue)
        {
            // 许可被拒（开关关了 / 认领失效 / 写入超时隔离）= 这一轮没发成帧，不能算设备失联
            if (dev.Handle.IsOperationAllowed(ActiveOperation.BatteryRead))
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
