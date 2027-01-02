using VigilWatt.Core.Hid;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Plugins.Mchose;

/// <summary>
/// 功 能： 迈从 K7 Ultra 的官方 Feature 0x11/0x06 查询流程（只发一条只读状态命令）。
/// 2026/12/03 12:00:00 20211
/// 官方先等 inputreport 再 GetFeature；无通知时窗口末尾兜底读一次，见 docs/hardware/brands/mchose.md §7。
/// </summary>
internal static class MchoseK7UltraProtocol
{
    public static async Task<MchoseK7UltraReading?> QueryAsync(
        HidDeviceHandle handle, bool writesEnabled,
        ActiveOperation operation = ActiveOperation.BatteryRead)
    {
        var spec = MchoseK7UltraCodec.Spec;
        if (!writesEnabled) return null;
        if (handle.Info.FeatureReportLength < spec.ResponseLength) return null;

        var query = MchoseK7UltraCodec.BuildBatteryQueryPayload();
        if (!handle.SetFeature(
                spec.ReportId, query, operation, spec.ResponseLength))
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
                    Log.Debug($"迈从 K7 Ultra 收到非电量通知，继续等待通知: {handle.Info.DevicePath}");
                return notification;
            },
            () => handle.GetFeature(spec.ReportId, operation, spec.ResponseLength),
            spec.WindowMs, spec.Attempts,
            waitForNotification: handle.Info.InputReportLength > 0).ConfigureAwait(false);
    }

    /// <summary>查询窗口：回显不提供链路证据，保留可辨识的断连应答。</summary>
    internal static Task<MchoseK7UltraReading?> ReadWindowAsync(
        Func<Task<byte[]?>> readInput,
        Func<byte[]?> readFeature,
        int windowMs,
        int attempts)
        => ReadWindowAsync(readInput, readFeature, windowMs, attempts, waitForNotification: false);

    /// <summary>有输入端点时先等 13 1A F9 通知再 GetFeature；过早读会打断 Realtek 接收器的在途无线查询。</summary>
    internal static async Task<MchoseK7UltraReading?> ReadWindowAsync(
        Func<Task<byte[]?>> readInput,
        Func<byte[]?> readFeature,
        int windowMs,
        int attempts,
        bool waitForNotification)
    {
        MchoseK7UltraReading? lastDisconnected = null;
        bool featureRead = false;
        int timeouts = 0;
        int maxReads = waitForNotification ? Math.Max(attempts * 4, attempts) : attempts;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int reads = 0; reads < maxReads && timeouts < attempts && timer.ElapsedMilliseconds < windowMs; reads++)
        {
            var notification = await readInput().ConfigureAwait(false);
            if (notification is null) timeouts++;

            if (waitForNotification
                && (notification is null || !MchoseK7UltraCodec.IsBatteryNotification(notification)))
                continue;

            if (timer.ElapsedMilliseconds >= windowMs) break;
            featureRead = true;
            if (TryReadFeature(readFeature, ref lastDisconnected) is { } connected)
                return connected;
        }

        if (waitForNotification && !featureRead
            && TryReadFeature(readFeature, ref lastDisconnected) is { } fallback)
            return fallback;
        return lastDisconnected;
    }

    private static MchoseK7UltraReading? TryReadFeature(
        Func<byte[]?> readFeature, ref MchoseK7UltraReading? lastDisconnected)
    {
        var input = readFeature();
        if (input is { Length: > 1 } && input[0] == MchoseK7UltraCodec.ReportId &&
            input.AsSpan(1).SequenceEqual(MchoseK7UltraCodec.Spec.QueryPayload)) return null;
        if (input == null || !MchoseK7UltraCodec.TryParse(input, out var reading)) return null;
        if (!reading.Connected)
        {
            lastDisconnected = reading;
            return null;
        }
        Log.Info($"迈从 K7 Ultra 解析: 电量={reading.Percent} 充电={reading.Charging} " +
                 $"连接={reading.Connection} 自报={reading.Vid:X4}:{reading.Pid:X4} " +
                 $"原始={Log.Hex(input)}");
        return reading;
    }
}
