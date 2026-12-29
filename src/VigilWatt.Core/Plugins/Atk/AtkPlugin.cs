using ReportType = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Atk;

/// <summary>
/// 功 能： ATK/VXE 鼠标与键盘只读电量插件。
/// 2026/10/20 22:14:00 Yang
/// 2026/10/26 22:40:03 ranxue：接入 A9 Air 大师版+（接收器 0x1278 / 本体 0x1293），双连接改留本体
/// 帧结构与实测依据见 docs/hardware/brands/atk.md（§2.2 §3.3 §4）；编解码在 AtkCodec。
/// </summary>
public sealed class AtkPlugin : BatteryPluginBase
{
    public override string Name => "Atk";                 // AppSettings.PluginEnabled 的 key
    public override string DisplayName => "ATK";
    public override string DisplayNameEn => "ATK";
    /// <summary>一套开关管鼠标与键盘两条链路：具体图标由 <see cref="ResolveKind"/> 按链路给。</summary>
    public override DeviceKind Kind => DeviceKind.Unknown;

    protected override DeviceKind ResolveKind(string protocol)
        => protocol == ProtocolVia ? DeviceKind.Keyboard : DeviceKind.Mouse;

    // 参与 15 秒发现节拍：基类的"熔断期半开探活"（NudgeHalfOpen）挂在这条节拍上，
    // 鼠标睡醒后最多 15~30 秒被发现，而不是干等一整轮 60 秒主轮询。
    // 前提（接口约定）：ProbeCooldown 必须明显小于 15 秒 —— 这里是 10 秒，满足；
    // 已认领的设备 Attach 直接返回、零写入，所以这条节拍不会抬高实际写入频率。
    // 注：原注释按社区指南"主动通信不进 15 秒节拍"保持 false，2026-10-27 因唤醒感知需求改为 true，
    // 写入仍由 ProbeCooldown 兜住，实测探活最坏 ≈ 1 帧/30 秒。
    public override bool SupportsDiscoveryProbe => true;

    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(10);

    // 熔断期半开探活（基类 NudgeHalfOpen）：鼠标休眠是常态，每睡一次就顶高一档退避，
    // 用户真去用时正好撞在 4~5 分钟的退避里，看到的就是"电量卡死、要手动刷新"
    // （2026-10-27 实机日志：熔断第 4 次 240 秒 → 4 分半后才恢复）。30 秒 = 每轮主轮询都允许一帧探活，
    // 失败不记账、不升档；设备一应答就由 ReportPollAnswered 清零档位。
    protected override TimeSpan BreakerProbeInterval => TimeSpan.FromSeconds(30);

    // null 与"被熔断挡住"不可区分 → 基类不自动记账，由 PollDevice 自报账
    protected override OfflinePolicy Offline => new() { Silence = TimeSpan.Zero, CountPollFailures = false };

    private static string ProtocolVia => AtkRoutes.Protocol(AtkRoutes.Family.Via);
    private static string ProtocolMouse => AtkRoutes.Protocol(AtkRoutes.Family.Mouse);
    private static string ProtocolFf05 => AtkRoutes.Protocol(AtkRoutes.Family.Register);

    protected override TimeSpan ResolveProbeCooldown(HidDeviceInfo info)
        => AtkRoutes.Reserved(info) ? TimeSpan.FromSeconds(60) : base.ResolveProbeCooldown(info);

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
    {
        var route = AtkRoutes.Resolve(info);
        if (operation != ActiveOperation.BatteryRead || route == null) return false;
        if (route.Family == AtkRoutes.Family.Via) return r.IsOutput(AtkViaCodec.CreateQuery(info.OutputReportLength));
        var expected = route.Request is { } query ? AtkFf05Codec.BuildQuery(query) : AtkCodec.BuildQuery();
        return r.IsOutput(expected) || (!AtkRoutes.Reserved(info) && r.Kind == HidTransfer.ControlOutput &&
            r.Id == expected[0] && r.Length == expected.Length && r.Data.Span.SequenceEqual(expected));
    }

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info) => AtkRoutes.Resolve(info) != null;

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => AtkRoutes.Resolve(opened) is { } route && route == AtkRoutes.Resolve(current)
            && opened.Version == current.Version && opened.Product == current.Product
            && opened.OutputReportId == current.OutputReportId && opened.SerialNumber == current.SerialNumber;

    protected override IReadOnlyCollection<string> SkipPathsForThisPass(
        IReadOnlyList<HidDeviceInfo> availableDevices)
    {
        var routes = availableDevices.Select(info => (Info: info, Row: AtkRoutes.Resolve(info)))
            .Where(item => item.Row is { Group.Length: > 0 }).ToArray();
        return routes.Where(item => item.Row!.Receiver && UniqueCablePair(item.Info,
                routes.Where(x => x.Row!.Receiver && x.Row.Group == item.Row!.Group).Select(x => x.Info),
                routes.Where(x => !x.Row!.Receiver && x.Row.Group == item.Row!.Group).Select(x => x.Info)))
            .Select(item => item.Info)
            .Select(info => info.DevicePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    protected override string IdFor(string devicePath)
        => AtkRoutes.FromPath(devicePath) is { Group.Length: > 0 } row
            ? $"{Name.ToLowerInvariant()}:atk-{row.Group}" : base.IdFor(devicePath);

    protected override string BuildDisplayName(HidDeviceInfo info)
    {
        // 同组可能更换本体，不能把上一次有线连接的产品串交给新接收器。
        if (AtkRoutes.Resolve(info)?.Model is { } known) return known;
        return string.IsNullOrWhiteSpace(info.Product) ? $"{DisplayName} ({info.VidPid})" : info.Product;
    }

    /// <summary>写查询帧；确认未提交时才可改用同一句柄的控制传输。</summary>
    private static bool WriteQuery(HidDeviceHandle handle, byte[] frame)
    {
        if (AtkRoutes.Reserved(handle.Info))
        {
            // 社区样本只验证过当前集合的中断 OUT，不能改走控制传输。
            return AtkRoutes.Resolve(handle.Info) != null
                && handle.HasReport(ReportType.HidP_Output, frame[0], frame.Length)
                && handle.HasReport(ReportType.HidP_Input, frame[0], frame.Length)
                && handle.WriteOutput(frame, TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead);
        }
        var result = handle.WriteOutputDetailed(
            frame, TimeSpan.FromSeconds(1), ActiveOperation.BatteryRead, quiet: true);
        if (result.Completed) return true;
        // 只有提交前失败才能证明前一条没有发出；超时/隔离不得再开备用通道。
        if (result.Outcome == HidWriteOutcome.FailedBeforeSend)
            return handle.SendOutputReportDetailed(frame, ActiveOperation.BatteryRead)
                == HidWriteOutcome.Completed;
        return false;
    }

    /// <summary>读电量响应：最多约 1.5 秒，过滤掉队列里的普通鼠标报文。</summary>
    private static byte[]? ReadBatteryResponse(HidDeviceHandle handle, TimeSpan window)
    {
        var deadline = DateTimeOffset.UtcNow + window;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(50));
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (AtkCodec.TryParseReply(input) is not null)
                return input;
        }
        return null;
    }

    // ------------------------------------------------------------------ 基类钩子

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
    {
        // 打开后按当前身份重新选路，未登记接口不尝试其他协议。
        if (!WritesEnabled || AtkRoutes.Resolve(handle.Info) is not { } route) return null;
        if (route.Family == AtkRoutes.Family.Via)
        {
            var kb = QueryVia(handle);
            return kb.HasValue
                ? (ProtocolVia, kb.Value.Percent, kb.Value.Charging ? ChargingState.Charging : ChargingState.Discharging)
                : null;
        }

        if (route.Family == AtkRoutes.Family.Register)
        {
            var ff05 = QueryFf05(handle, out _);
            return ff05 is { } v ? (ProtocolFf05, v.Percent, v.Charging) : null;
        }

        if (handle.Info.OutputReportLength < AtkCodec.ReportLength) return null;

        if (!WriteQuery(handle, AtkCodec.BuildQuery())) return null;
        if (AtkCodec.TryParseReply(ReadBatteryResponse(handle, TimeSpan.FromSeconds(2))) is not { } r)
            return null;
        return (ProtocolMouse, r.Percent, r.Charging);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev) || AtkRoutes.Resolve(dev.Handle.Info) is not { } route
            || AtkRoutes.Protocol(route.Family) != dev.Protocol)
            return null;                          // 未发帧（开关关闭/熔断中），不计失败

        if (dev.Protocol == ProtocolVia)
        {
            var via = QueryVia(dev.Handle);
            if (via.HasValue) ReportPollAnswered(dev);
            else ReportPollFailure(dev);
            return via.HasValue
                ? (via.Value.Percent, via.Value.Charging ? ChargingState.Charging : ChargingState.Discharging)
                : null;
        }

        if (dev.Protocol == ProtocolFf05)
        {
            var ff05 = QueryFf05(dev.Handle, out bool frameSent);
            if (ff05.HasValue) ReportPollAnswered(dev);
            // 发出去没回 = 设备在睡，该记账；帧没发出去 = 句柄失效，不计失败（与下面的 FF02 分支同理）。
            else if (frameSent) ReportPollFailure(dev);
            return ff05 is { } v ? (v.Percent, v.Charging) : null;
        }

        if (route.Vendor != null && dev.HalfOpenProbe) return null;
        if (!WriteQuery(dev.Handle, AtkCodec.BuildQuery()))
        {
            // 写失败 = 句柄已失效（设备被拔出，或 Windows 重新枚举了 HID 设备），
            // **不计失败**：基类下一轮扫描会移除旧记录并重新认领。计失败会误触熔断，
            // 让另一台设备假离线 30~60 秒（2026-10-23 实机复现）。
            return null;
        }

        var parsed = AtkCodec.TryParseReply(ReadBatteryResponse(dev.Handle, TimeSpan.FromSeconds(2)));
        if (parsed.HasValue) ReportPollAnswered(dev);   // 应答 → 清零失败计数、提前解除熔断
        else if (route.Vendor == null) ReportPollFailure(dev);
        return parsed;
    }

    /// <summary>新固件链路：发一条 FF05 寄存器读，在 1 秒内等电量响应。</summary>
    private static (int Percent, ChargingState Charging)? QueryFf05(HidDeviceHandle handle, out bool frameSent)
    {
        frameSent = false;
        if (!IsWritesEnabled("Atk")) return null;

        // 复用同一句柄的受控后备，未知终态绝不改开新句柄。
        if (AtkRoutes.Resolve(handle.Info) is not { Request: { } request }) return null;
        var frame = AtkFf05Codec.BuildQuery(request);
        if (!handle.HasReport(ReportType.HidP_Output, AtkFf05Codec.ReportId, frame.Length) ||
            !handle.HasReport(ReportType.HidP_Input, AtkFf05Codec.ReportId, frame.Length) ||
            !WriteQuery(handle, frame)) return null;
        frameSent = true;

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(50));
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (input == null) continue;
            if (AtkFf05Codec.TryParse(input) is not { } r)
            {
                if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"ATK FF05 忽略非电量响应: {Log.Hex(input)}");
                continue;
            }
            Log.Info($"ATK FF05 电量查询: {r.Percent}% 电压={r.Millivolts}mV 原始={Log.Hex(input)}");
            return (r.Percent, r.Charging);
        }
        Log.Once(LogLevel.Debug, $"atk-ff05-silent:{PluginUtils.StableHash(handle.Info.DevicePath)}",
            $"ATK FF05 查询无响应（多半在睡，恢复应答后会再记一条）: {PluginUtils.StableHash(handle.Info.DevicePath)}");
        return null;
    }

    /// <summary>键盘链路：发一条 VIA 查询，在 1 秒内等电量响应。</summary>
    private static (int Percent, bool Charging)? QueryVia(HidDeviceHandle handle)
    {
        if (!IsWritesEnabled("Atk")) return null;
        if (handle.Info.OutputReportId == null &&
            !handle.HasReport(ReportType.HidP_Output, AtkViaCodec.ReportId, handle.Info.OutputReportLength))
            return null;
        if (!handle.WriteOutput(AtkViaCodec.CreateQuery(handle.Info.OutputReportLength),
                TimeSpan.FromMilliseconds(500), ActiveOperation.BatteryRead))
            return null;

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(1);
        while (DateTime.UtcNow < deadline)
        {
            var input = handle.ReadInput(TimeSpan.FromMilliseconds(300));
            if (!handle.IsOperationAllowed(ActiveOperation.BatteryRead)) return null;
            if (input == null) continue;
            if (!AtkViaCodec.TryParse(input, out int percent, out bool charging))
            {
                if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"ATK 键盘忽略非电量响应: {Log.Hex(input)}");
                continue;
            }
            Log.Info($"ATK 键盘 VIA 电量查询: {percent}% 充电={charging} 原始={Log.Hex(input)}");
            return (percent, charging);
        }
        Log.Once(LogLevel.Debug, $"atk-kb-silent:{PluginUtils.StableHash(handle.Info.DevicePath)}",
            $"ATK 键盘查询无响应（多半在睡，恢复应答后会再记一条）: {PluginUtils.StableHash(handle.Info.DevicePath)}");
        return null;
    }
}
