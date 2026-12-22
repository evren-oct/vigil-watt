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

    /// <summary>查询窗口：echo 只在窗口结束后作为未连接返回，窗口内继续读回。</summary>
    internal static async Task<MchoseK7UltraReading?> ReadWindowAsync(
        Func<Task<byte[]?>> readInput,
        Func<byte[]?> readFeature,
        int windowMs,
        int attempts)
    {
        MchoseK7UltraReading? lastDisconnected = null;
        var deadline = DateTime.UtcNow.AddMilliseconds(windowMs);
        for (int attempt = 0; attempt < attempts && DateTime.UtcNow < deadline; attempt++)
        {
            // 即使通知没到也轮询 Feature：部分接口不推通知；早读回显不能立刻采信。
            await readInput().ConfigureAwait(false);
            var input = readFeature();
            if (input != null && MchoseK7UltraCodec.TryParse(input, out var reading))
            {
                // 全零回显与真实 breakConnect 都解成未连接；不能在窗口内立刻采信，
                // 否则第一轮早读会把一台已连接的 K7 判成离线。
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
