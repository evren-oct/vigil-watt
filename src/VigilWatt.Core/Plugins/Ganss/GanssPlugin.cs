using System.Diagnostics;
using Report = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;
using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Ganss;

/// <summary>
/// 功 能： 按接收器与产品指纹区分高斯及狼蛛键盘查询。
/// 2026/10/19 19:45:00 xliu；2026/10/21 扩展 F108 Pro——两者 HID 层同指纹，只能按产品名分品牌。
/// 协议与验证范围见 docs/hardware/brands/ganss.md；共用号段的陷阱见 docs/hardware/protocols.md §2。
/// </summary>
public sealed class GanssPlugin : BatteryPluginBase
{
    public override string Name => "Ganss";
    /// <summary>两个协议两个品牌、共用一个开关：具体是哪台由 <see cref="BuildDisplayName"/> 决定。</summary>
    public override string DisplayName => "高斯 / 狼蛛";
    public override string DisplayNameEn => "GANSS / AULA";
    public override DeviceKind Kind => DeviceKind.Keyboard;
    protected override OfflinePolicy Offline { get; } = new() { CountPollFailures = false };

    internal override bool AllowsRequest(HidDeviceInfo info, ActiveOperation operation, HidRequest r)
        => AllowsActiveOperation(info, operation) && r.Length == info.OutputReportLength
            && r.IsOutput(GanssSonix.Matches(info) ? GanssSonix.Query() : GanssCodec.CreateQuery());

    protected override bool AllowsActiveOperation(HidDeviceInfo info, ActiveOperation operation)
        => operation == ActiveOperation.BatteryRead && IsCandidate(info) &&
           (!GanssSonix.Matches(info) || GanssSonix.Authorized);

    protected override CapabilitySet CapabilitiesOf(HidDeviceInfo info)
        => GanssSonix.Matches(info) ? GanssSonix.Capabilities : base.CapabilitiesOf(info);

    protected override int MinValidPercent(HidDeviceInfo info)
        => GanssSonix.Matches(info) ? 1 : base.MinValidPercent(info);

    public override bool IsKnownMatchCandidate(HidDeviceInfo info) => GanssSonix.Matches(info) || (GanssCodec.LooksLikeGanss(info.Product) && IsCandidate(info));

    protected override bool IsCandidate(HidDeviceInfo info)
    {
        if (GanssSonix.Matches(info)) return GanssSonix.Authorized;
        if (GanssCodec.IsSupportedInterface(info.VendorId, info.ProductId, info.DevicePath, info.Product,
                info.UsagePage, info.Usage, info.InputReportLength, info.OutputReportLength,
                info.OutputReportId))
            return true;

        // 五条判据全部硬绑，换固件或批次就静默认领失败；同 VID/PID 留一条诊断，否则用户只看到"键盘没出现"。
        if (info.VendorId == GanssCodec.VendorId && info.ProductId == GanssCodec.ProductId)
            Log.InfoThrottled($"ganss-nomatch:{info.DevicePath}",
                $"GANSS 接口判据不符，未认领: {info.VidPid}", TimeSpan.FromMinutes(10));
        return false;
    }

    // 基类只走 ProbeAsync（本类已覆写）；保留转接，万一将来改回同步探测路径也不会失效。
    protected override (string Protocol, int? Percent, ChargingState Charging)? Probe(HidDeviceHandle handle)
        => ProbeAsync(handle).GetAwaiter().GetResult();

    protected override async Task<(string Protocol, int? Percent, ChargingState Charging)?> ProbeAsync(
        HidDeviceHandle handle)
    {
        var result = await QueryAsync(handle).ConfigureAwait(false);
        var protocol = GanssSonix.Matches(handle.Info) ? GanssSonix.Protocol : "ganss-gs3104t-pro-v1";
        return result is { } value ? (protocol, value.Percent, value.Charging) : null;
    }

    protected override (int? Percent, ChargingState Charging)? PollDevice(TrackedDevice dev)
    {
        if (!CanWrite(dev)) return null;
        var result = QueryAsync(dev.Handle).GetAwaiter().GetResult();
        if (!result.HasValue)
        {
            if (dev.Handle.IsOperationAllowed(ActiveOperation.BatteryRead))
                ReportPollFailure(dev);
            return null;
        }
        ReportPollAnswered(dev);
        return result;
    }

    private async Task<(int Percent, ChargingState Charging)?> QueryAsync(HidDeviceHandle handle)
    {
        // 写点再次校验开关和完整接口，禁止把同 VID/PID 的其它集合当作厂商通道。
        if (!WritesEnabled || !IsCandidate(handle.Info)) return null;
        bool sonix = GanssSonix.Matches(handle.Info);
        var query = sonix ? GanssSonix.Query() : GanssCodec.CreateQuery();
        if (sonix && (!handle.HasReport(Report.HidP_Output, query[0], query.Length) ||
            !handle.HasReport(Report.HidP_Input, query[0], query.Length))) return null;
        if (sonix && !await GanssSonix.WaitForQuietAsync(handle).ConfigureAwait(false)) return null;
        if (!handle.WriteOutput(query, TimeSpan.FromMilliseconds(500),
                ActiveOperation.BatteryRead))
            return null;
        var elapsed = Stopwatch.StartNew();
        var window = TimeSpan.FromMilliseconds(750);
        while (elapsed.Elapsed < window)
        {
            var remaining = window - elapsed.Elapsed;
            if (remaining <= TimeSpan.Zero) break;
            var input = await handle.ReadInputAsync(remaining).ConfigureAwait(false);
            if (input == null || elapsed.Elapsed >= window || !handle.IsOperationAllowed(ActiveOperation.BatteryRead)) break;
            if (sonix)
            {
                if (GanssSonix.Decode(input) is { } reading) return reading;
                continue;
            }
            if (!GanssCodec.TryParse(input, out int percent))
            {
                // 同一集合可能混入键盘输入，不记录原始内容。
                continue;
            }
            Log.Info($"GANSS 电量查询: {percent}%");
            return (percent, ChargingState.Unknown);
        }
        Log.Warn("GANSS 电量查询未收到有效响应");
        return null;
    }

    protected override bool CanReuseRoute(HidDeviceInfo opened, HidDeviceInfo current)
        => IsCandidate(current) && opened.Product == current.Product &&
           opened.SerialNumber == current.SerialNumber && opened.OutputReportId == current.OutputReportId;

    protected override string BuildDisplayName(HidDeviceInfo info)
        => GanssSonix.Matches(info) ? GanssSonix.Model : GanssCodec.DisplayNameFor(info.Product);
}
