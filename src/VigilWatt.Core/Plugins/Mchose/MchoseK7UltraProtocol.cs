using VigilWatt.Core.Hid;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 K7 Ultra 的官方 Feature 0x11/0x06 查询流程（只发一条只读状态命令）。
/// 2026/12/03 12:00:00 20211
/// 官方先等 inputreport 再 GetFeature；这里同时轮询 Feature，兼容不推通知的接口，见 docs/hardware/brands/mchose.md §7。
/// </summary>
internal static class MchoseK7UltraProtocol
{
    public static async Task<MchoseK7UltraReading?> QueryAsync(
        HidDeviceHandle handle, bool writesEnabled)
    {
        var spec = MchoseK7UltraCodec.Spec;
        if (!writesEnabled) return null;
        if (handle.Info.FeatureReportLength < spec.ResponseLength) return null;

        var query = MchoseK7UltraCodec.BuildBatteryQueryPayload();
        if (!handle.SetFeature(
                spec.ReportId, query, ActiveOperation.BatteryRead, spec.ResponseLength))
        {
            Log.Debug($"迈从 K7 Ultra Feature 查询写入失败: {handle.Info.DevicePath}");
            return null;
        }

        return await ReadWindowAsync(
            async () =>
            {
                // 官方把 inputreport 当“可以读了”的信号；有输入端点就顺手收掉，避免堆积。
                if (handle.Info.InputReportLength == 0)
                {
                    await Task.Delay(spec.PollIntervalMs).ConfigureAwait(false);
                    return null;
                }

                var notification = await handle.ReadInputAsync(
                    TimeSpan.FromMilliseconds(spec.PollIntervalMs)).ConfigureAwait(false);
                if (notification != null && !MchoseK7UltraCodec.IsBatteryNotification(notification))
                    Log.Debug($"迈从 K7 Ultra 收到非电量通知，继续轮询 Feature: {handle.Info.DevicePath}");
                return notification;
            },
            () => handle.GetFeature(spec.ReportId, ActiveOperation.BatteryRead, spec.ResponseLength),
            spec.WindowMs, spec.Attempts).ConfigureAwait(false);
    }

    /// <summary>查询窗口：回显不提供链路证据，保留可辨识的断连应答。</summary>
    internal static async Task<MchoseK7UltraReading?> ReadWindowAsync(
        Func<Task<byte[]?>> readInput,
        Func<byte[]?> readFeature,
        int windowMs,
        int attempts)
    {
        MchoseK7UltraReading? lastDisconnected = null;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int attempt = 0; attempt < attempts && timer.ElapsedMilliseconds < windowMs; attempt++)
        {
            // 即使通知没到也轮询 Feature：部分接口不推通知；早读回显不能立刻采信。
            await readInput().ConfigureAwait(false);
            if (timer.ElapsedMilliseconds >= windowMs) break;
            var input = readFeature();
            if (input is { Length: > 1 } && input[0] == MchoseK7UltraCodec.ReportId &&
                input.AsSpan(1).SequenceEqual(MchoseK7UltraCodec.Spec.QueryPayload)) continue;
            if (input != null && MchoseK7UltraCodec.TryParse(input, out var reading))
            {
                if (!reading.Connected)
                {
                    lastDisconnected = reading;
                    continue;
                }
                Log.Info($"迈从 K7 Ultra 解析: 电量={reading.Percent} 充电={reading.Charging} " +
                         $"连接={reading.Connection} 自报={reading.Vid:X4}:{reading.Pid:X4} " +
                         $"原始={Log.Hex(input)}");
                return reading;
            }
        }
        return lastDisconnected;
    }
}
