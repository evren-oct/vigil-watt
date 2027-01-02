using System.Diagnostics;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Valkyrie;

/// <summary>
/// 功 能： 瓦尔基里 VK99 电量查询（GANSS 同族查询-应答）。
/// 2026/10/25 12:00:00 xliu
/// 2026/12/26 15:00:00 Codex 首包交给后台监听。
/// 2026/12/30 改查询型：USBPcap 抓官方驱动的流量证实，所谓"15 秒自发推送"其实是驱动每 15 秒发一帧
///   <c>00 20 01 00 … 21</c>（与 GANSS 查询帧逐字节相同，ep 0x05 中断 OUT）后键盘在 ep 0x85 中断 IN 上的应答；
///   驱动不跑就一个帧都没有。故本插件自己发同款查询：15 秒发现节拍 + 60 秒主轮询，键盘醒着就应答。
/// 协议细节与抓包证据见 docs/hardware/brands/valkyrie.md。
/// </summary>
public sealed class ValkyriePlugin : BatteryPluginBase
{
    private const string ProtocolQuery = "vk99-query";

    public override string Name => "Valkyrie";
    public override string DisplayName => "瓦尔基里";
    public override string DisplayNameEn => "VALKYRIE";
    public override DeviceKind Kind => DeviceKind.Keyboard;

    /// <summary>要写帧的插件进 15 秒发现节拍走这条（<see cref="SupportsFastDiscovery"/> 只给纯被动零写入插件）：
    /// 键盘睡醒后最多 15~30 秒被读到，而不是干等 60 秒主轮询。写入频率由 <see cref="ProbeCooldown"/> 兜住——
    /// 键盘睡着时最坏 1 帧/15 秒，认领后 Attach 对已知设备直接返回、零写入。</summary>
    public override bool SupportsDiscoveryProbe => true;

    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    /// <summary>熔断期半开探活：键盘休眠是常态，每睡一次就顶高一档退避，用户回来敲键时正好撞在 4~5 分钟的退避里。
    /// 30 秒 = 发现节拍里每 30 秒允许一帧探活，失败不记账、不升档；一应答就由 <c>ReportPollAnswered</c> 清零档位（ATK 同款）。</summary>
    protected override TimeSpan BreakerProbeInterval => TimeSpan.FromSeconds(30);

    /// <summary>null 与"未开写入 / 熔断中 / 许可被拒"不可区分 → 基类不自动记账，由 <see cref="PollDevice"/> 自报账。</summary>
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    /// <summary>本句柄只许出一帧：GANSS 同族电量查询（中断 OUT）。别的操作、别的帧一概拒绝。</summary>
    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => AllowsActiveOperation(info, operation) && r.IsOutput(GanssCodec.CreateQuery());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation is ActiveOperation.BatteryRead or ActiveOperation.DiscoveryProbe && IsCandidate(info);

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (ValkyrieCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.Product, info.UsagePage,
                info.Usage, info.InputReportLength, info.OutputReportLength, info.OutputReportId))
            return true;

        // 同族电量页上产品名不符时留一条诊断，否则用户只看到"键盘没出现"；键盘/鼠标/RGB 集合不记。
        if (info.VendorId == ValkyrieCodec.VendorId && info.ProductId == ValkyrieCodec.Vk99Pid
            && info.UsagePage == 0xFF60) // protocol-data-exception: 只为诊断限流，取值同 GanssCodec.MatchesBatteryInterface
            Log.InfoThrottled($"valkyrie-nomatch:{info.DevicePath}",
                $"瓦尔基里 接口判据不符，未认领: {info} path={info.DevicePath}", TimeSpan.FromMinutes(10));
        return false;
    }

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Version == current.Version && opened.SerialNumber == current.SerialNumber;

    /// <summary>认领的只能是接收器的厂商通道（产品串就是 <c>VK99Pro Wireless Receiver</c>）：电量经 2.4G 无线链路到达，
    /// 插线 / 蓝牙会枚举成别的接口、不在判据内。按结构推断，来源记 <see cref="TelemetrySource.Inferred"/>——
    /// 应答帧里没有链路字段，不能冒充设备上报。</summary>
    protected override TelemetryValue<ConnectionKind> ConnectionOfProbe(HidDeviceInfo info)
        => IsCandidate(info)
            ? TelemetryValue<ConnectionKind>.Inferred(ConnectionKind.Wireless24G, DateTimeOffset.Now)
            : TelemetryValue<ConnectionKind>.Unknown;

    internal TelemetryValue<ConnectionKind> ConnectionForTest(HidDeviceInfo info) => ConnectionOfProbe(info);

    // 基类只走 ProbeAsync（本类已覆写）；保留转接，万一将来改回同步探测路径也不会失效。
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    /// <summary>探测 = 发一帧查询收应答：键盘醒着即认领（带电量）；睡着则空手进冷却，15 秒后再试。</summary>
    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        var read = await QueryAsync(handle, ActiveOperation.DiscoveryProbe).ConfigureAwait(false);
        return read is { } value ? (ProtocolQuery, value.Percent, value.Charging) : null;
    }

    internal Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeForTestAsync(
        HidDeviceHandle handle) => ProbeAsync(handle);

    /// <summary>主轮询同样发查询：键盘睡着时无应答，连续 3 轮熔断停写，之后由半开探活 / 发现节拍在它醒来时读回。</summary>
    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var result = QueryAsync(dev.Handle, ActiveOperation.BatteryRead).GetAwaiter().GetResult();
        if (!result.HasValue)
        {
            // 许可被拒（开关关了 / 认领失效 / 写入超时隔离）= 这一轮没发成帧，不能算设备失联
            if (dev.Handle.IsOperationAllowed(ActiveOperation.BatteryRead))
                ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return result;
    }

    /// <summary>
    /// 一次查询-应答：中断 OUT 发查询帧（官方驱动抓包同款路径 ep 0x05）→ 1 秒窗口内从中断 IN 管道收应答
    /// （抓包：ep 0x85，头 <c>00 20 01 00</c>、[4]=电量、尾字节=前 32 字节求和）。本集合只跑厂商报文，
    /// 解析不成的帧直接跳过、不记录原始内容。
    /// </summary>
    private async Task<(int Percent, ChargingState Charging)?> QueryAsync(
        HidDeviceHandle handle, ActiveOperation operation)
    {
        // 写点再次校验开关和完整接口：同 VID/PID 还住着 GANSS / 狼蛛 / RGB 通道，绝不能向它们发帧。
        if (!WritesEnabled || !IsCandidate(handle.Info)) return null;
        var query = GanssCodec.CreateQuery();
        if (!handle.WriteOutput(query, TimeSpan.FromMilliseconds(500), operation, quiet: true)) return null;

        var elapsed = Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(1000);
        while (elapsed.Elapsed < window)
        {
            var remaining = window - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(remaining).ConfigureAwait(false);
            if (input == null || elapsed.Elapsed >= window || !handle.IsOperationAllowed(operation)) break;
            if (!GanssCodec.TryParse(input, out int percent)) continue;
            Log.ResetOnce(SilentKey(handle));
            Log.Info($"瓦尔基里 VK99 电量查询: {percent}%");
            return (percent, ChargingState.Unknown);
        }
        // 探测会随发现节拍反复失败（键盘睡着是常态），同一设备只记一条，恢复应答后再记一条。
        Log.Once(LogLevel.Debug, SilentKey(handle),
            $"瓦尔基里 VK99 查询无响应（多半在睡，恢复应答后会再记一条）: {PluginUtils.StableHash(handle.Info.DevicePath)}");
        return null;
    }

    private static string SilentKey(HidDeviceHandle handle)
        => $"vk99-silent:{PluginUtils.StableHash(handle.Info.DevicePath)}";

    protected override string BuildDisplayName(HidDeviceInfo info) => "瓦尔基里 VK99";
}
