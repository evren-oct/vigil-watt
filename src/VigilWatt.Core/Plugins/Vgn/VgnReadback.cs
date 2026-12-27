using VigilWatt.Core.Hid;
using VigilWatt.Core.Models;
using ReportType = VigilWatt.Core.Hid.NativeHid.HIDP_REPORT_TYPE;

namespace VigilWatt.Core.Plugins.Vgn;

/// <summary>
/// 功 能：在已授权句柄上执行单次电量读取，或只解析已有输入帧。
/// 2026/12/24 23:04:00 Codex
/// </summary>
internal static class VgnReadback
{
    internal static (int Percent, ChargingState Charging)? Read(HidDeviceHandle handle, VgnRoutes.Entry route, Action? exhausted = null)
    {
        if (VgnRoutes.Resolve(handle.Info) != route) return null;
        const ActiveOperation operation = ActiveOperation.BatteryRead;
        if (route.Enabled)
        {
            var request = VgnRoutes.Request(route);
            if (route.Feature)
            {
                if (!handle.HasReport(ReportType.HidP_Feature, 0, request.Length) ||
                    !handle.SetFeature(0, request[1..], operation, request.Length)) return null;
                Thread.Sleep(60);
                var reply = handle.GetFeature(0, operation, request.Length);
                return reply == null ? null : Decode(route.Query!, reply);
            }
            byte inputId = VgnRoutes.ForInput(route.Query!, request.Length)!.Signature[0];
            if (!handle.HasReport(ReportType.HidP_Output, request[0], request.Length) ||
                !handle.HasReport(ReportType.HidP_Input, inputId, request.Length) ||
                !handle.WriteOutput(request, TimeSpan.FromMilliseconds(500), operation, quiet: true)) return null;
        }

        // 认领后只有监听线程读被动接口，避免与轮询争抢同一帧。
        int attempts = route.Enabled ? 8 : 4;
        while (attempts-- > 0 && !handle.IsDisposed)
        {
            var (frame, timeout) = handle.ReadInputResultAsync(TimeSpan.FromMilliseconds(100)).GetAwaiter().GetResult();
            if (route.Enabled && !handle.IsOperationAllowed(operation)) return null;
            if (frame == null && !timeout) return null;
            if (frame != null && DecodeInput(route, frame, handle.Info.InputReportLength) is { } value)
                return value;
        }
        if (route.Enabled && attempts < 0 && handle.IsOperationAllowed(operation)) exhausted?.Invoke();
        return null;
    }

    internal static (int Percent, ChargingState Charging)? DecodeInput(VgnRoutes.Entry route, byte[] frame, int size)
    {
        if (frame.Length != size || (route.Query ?? route.Listen) is not string mode) return null;
        var value = Decode(mode, frame);
        // 同族被动帧只能提供电量，不能继承另一型号的充电语义。
        if (value is { } reading && route.Listen != null) return (reading.Percent, ChargingState.Unknown);
        return value;
    }

    internal static (int Percent, ChargingState Charging)? Decode(string mode, byte[] r)
    {
        var rule = VgnRoutes.ForInput(mode, r.Length);
        if (rule == null || !r.AsSpan().StartsWith(rule.Signature)) return null;
        foreach (var check in rule.Checks)
        {
            int value = r[check[0]];
            if (value < check[1] || value > check[2] ||
                (check.Length > 3 && !check.AsSpan(3).Contains(value))) return null;
        }
        if (rule.Checksum == "sum" && r[^1] != VgnRoutes.Sum(r.AsSpan(0, r.Length - 1))) return null;
        if (rule.Checksum == "tail" && (rule.ChecksumAt is not int at ||
            r[at] != VgnRoutes.Sum(r.AsSpan(at + 1)))) return null;
        if (rule.Checksum == "vendor17" && !VgnY2Codec.TryParseBattery(r, out _, out _, out _)) return null;

        int percent = r[rule.Level] & rule.LevelMask;
        if (rule.RejectEcho == percent && !r.AsSpan(rule.Level + 1).ContainsAnyExcept((byte)0)) return null;
        if (rule.Levels != null) percent = rule.Levels.GetValueOrDefault(percent);
        if (percent is < 1 or > 100) return null;
        var state = ChargingState.Unknown;
        if (rule.Charge is int offset && rule.Charging is int charging)
        {
            int flags = r[offset] & rule.Mask;
            if (flags == 0 || flags == charging)
                state = ChargingStateMap.FromChargingFlag(flags == charging, percent);
        }
        return (percent, state);
    }
}
