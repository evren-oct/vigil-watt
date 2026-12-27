using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Hecate;

/// <summary>
/// 功 能： HECATE 2.4G 鼠标插件：被动听状态帧 + 主动查询（写 0x04 查询帧）。
/// 2026/10/21 00:00:00 xliu
/// 会写帧故开关默认关闭，开启后两条路径同时生效；协议与离线判定见 docs/hardware/brands/hecate.md §3。
/// </summary>
public sealed class HecatePlugin : BatteryPluginBase
{
    public const ushort HecateVid = 0x35BB;
    public const ushort G5mProPid = 0xD00B;
    public const ushort VendorUsagePage = 0xFF1C;
    public const ushort VendorUsage = 0x0092;

    public override string Name => "Hecate";
    public override string DisplayName => "漫步者电竞";
    public override string DisplayNameEn => "HECATE";
    public override DeviceKind Kind => DeviceKind.Mouse;
    // 会写帧的插件不进 15 秒快速发现档（避免探测写入被抬到 4 倍频），走 ≤60 秒常规节拍。
    public override bool SupportsFastDiscovery => false;
    protected override TimeSpan ProbeCooldown => TimeSpan.FromSeconds(5);
    protected override bool ProbeWrites => true;
    protected override bool SupportsPassiveListen => true;

    /// <summary>只有心跳、没有电量帧时设备仍在；标离线会从列表里消失。</summary>
    protected override bool NullPercentMeansOffline => false;

    /// <summary>探针听到了报文但没有电量帧：设备无应答（关机/休眠/不在 2.4G）。
    /// 主动查询模式下下一轮轮询会自动重试，不再需要用户打开 Connect 唤醒。</summary>
    public const string DormantProtocol = "2.4G（未收到应答：设备可能关机或休眠，恢复后自动更新）";

    // 只有已发出查询但整轮无有效应答时才记一次失败。
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => r.IsOutput(HecateCodec.CreateQuery());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info);

    protected override bool IsCandidate(HidDeviceInfo info)
        => info.VendorId == HecateVid && info.ProductId == G5mProPid
           && info.UsagePage == VendorUsagePage && info.Usage == VendorUsage
           && info.InputReportLength >= HecateCodec.ReportLength
           && info.OutputReportLength >= HecateCodec.ReportLength;

    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        // 主动查询先写一帧：Connect 关闭时被动流是静默的，查询让状态帧立刻回来，认领从
        // "6 秒等不到→休眠态" 变成 "亚秒级拿到真实电量"。
        if (WritesEnabled && ProbeWrites)
            handle.WriteOutput(HecateCodec.CreateQuery(), TimeSpan.FromMilliseconds(500),
                ActiveOperation.BatteryRead);

        var heard = await ListenAsync(handle, TimeSpan.FromSeconds(6)).ConfigureAwait(false);
        if (heard.Percent.HasValue) return ("2.4G", heard.Percent, heard.Charging);
        if (!heard.AnyInput) return null;
        return (DormantProtocol, null, ChargingState.Unknown);
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        int attempts = HecateQueryBudget.Attempts(dev.HalfOpenProbe, dev.BypassActive, dev.ConsecutiveFailures);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var result = QueryWithRetry(attempts, () => QueryOnce(dev), Thread.Sleep);
        if (result is not { } reading) return null;

        if (Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"HECATE 本轮查询耗时 {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F0}ms，有效电量={reading.Percent.HasValue}");
        if (reading.Percent.HasValue)
        {
            ReportPollAnswered(dev);
            return reading;
        }

        Log.Warn($"HECATE 本轮未收到有效电量应答（{attempts} 次查询）");
        ReportPollFailure(dev);
        return null;
    }

    // null 表示未确认发送成功，不能重试或记为设备无应答。只有已发送且电量为空才允许重试。
    internal static (int? Percent, ChargingState Charging)? QueryWithRetry(int attempts,
        Func<(int? Percent, ChargingState Charging)?> query, Action<TimeSpan> wait)
    {
        for (int attempt = 1; ; attempt++)
        {
            var result = query();
            if (result is not { } reading || reading.Percent.HasValue || attempt >= attempts)
                return result;
            wait(HecateQueryBudget.RetryGap);
        }
    }

    private (int? Percent, ChargingState Charging)? QueryOnce(TrackedDevice dev)
    {
        var handle = dev.Handle;
        if (!CanWrite(dev) || !IsCandidate(handle.Info)) return null;
        if (!handle.WriteOutput(HecateCodec.CreateQuery(), HecateQueryBudget.WriteTimeout,
                ActiveOperation.BatteryRead))
            return null;

        var heard = ListenAsync(handle, HecateQueryBudget.ListenWindow).GetAwaiter().GetResult();
        return (heard.Percent, heard.Charging);
    }

    protected override (int? Percent, ChargingState Charging, bool Offline)? TryParsePassiveInput(
        TrackedDevice dev, byte[] input)
    {
        var status = HecateCodec.Parse(input);
        if (status.Kind == HecateFrameKind.NotStatus)
        {
            if (Log.IsEnabled(LogLevel.Debug) && HecateCodec.IsHeartbeat(input))
                Log.Debug($"HECATE 心跳: {Log.Hex(input)}");
            return null;
        }

        if (dev.Status.Protocol != "2.4G")
            dev.Status.Protocol = "2.4G";

        Log.InfoOnChange($"hecate-status:{dev.Status.Id}",
            $"{status.ChargeFlag}|{status.Percent}|{status.Charging}",
            $"HECATE 状态帧: 电量={status.Percent}% 充电标志=0x{status.ChargeFlag:X2} " +
            $"充电状态={status.Charging} 原始={Log.Hex(input)}");

        if (status.Kind == HecateFrameKind.StatusInvalidPercent) return null;
        return (status.Percent, status.Charging, Offline: false);
    }

    private readonly record struct ProbeListen(bool AnyInput, int? Percent, ChargingState Charging);

    private static async Task<ProbeListen> ListenAsync(HidDeviceHandle handle, TimeSpan window)
    {
        bool anyInput = false;
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            var remaining = deadline - DateTime.UtcNow;
            var slice = remaining < TimeSpan.FromMilliseconds(500) ? remaining : TimeSpan.FromMilliseconds(500);
            if (slice <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(slice).ConfigureAwait(false);
            if (input == null) continue;
            anyInput = true;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"HECATE 收到报文: {Log.Hex(input)}");

            var status = HecateCodec.Parse(input);
            if (status.Kind == HecateFrameKind.Status)
                return new ProbeListen(true, status.Percent, status.Charging);
        }
        return new ProbeListen(anyInput, null, ChargingState.Unknown);
    }

    protected override string BuildDisplayName(HidDeviceInfo info)
        => string.IsNullOrWhiteSpace(info.Product) ? "HECATE G5M Pro" : info.Product;
}
