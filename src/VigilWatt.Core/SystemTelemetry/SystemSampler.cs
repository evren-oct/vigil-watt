using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 按接口计算连续采样增量与物理内存、处理器忙碌时间。
/// 2026/12/26 20:30:00 Codex
/// </summary>
public sealed class SystemSampler
{
    public readonly record struct Counter(ulong Received, ulong Sent);
    public readonly record struct Transfer(string Id, long Received, long Sent, double Seconds);
    public sealed record Sample(DateTimeOffset At, double? CpuPercent, ulong? TotalBytes,
        ulong? AvailableBytes, Transfer[] Transfers)
    {
        public double? Download => Transfers.Length == 0 ? null : Transfers.Sum(t => t.Received / t.Seconds);
        public double? Upload => Transfers.Length == 0 ? null : Transfers.Sum(t => t.Sent / t.Seconds);
        public double? MemoryPercent => TotalBytes is > 0 && AvailableBytes <= TotalBytes
            ? 100d * (TotalBytes.Value - AvailableBytes.GetValueOrDefault()) / TotalBytes.Value : null;
    }

    private readonly TimeProvider _clock;
    private Dictionary<string, Counter> _previous = new(StringComparer.OrdinalIgnoreCase);
    private long? _stamp;
    private (ulong Idle, ulong Kernel, ulong User)? _cpu;

    public SystemSampler(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    public void Reset()
    {
        _stamp = null;
        _previous.Clear();
        _cpu = null;
    }

    public static double? Busy(ulong idle, ulong kernel, ulong user)
    {
        double total = (double)kernel + user;
        return total > 0 && idle <= total ? 100 * (total - idle) / total : null;
    }

    public static Transfer? Delta(string id, Counter before, Counter after, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || after.Received < before.Received ||
            after.Sent < before.Sent || after.Received - before.Received > long.MaxValue ||
            after.Sent - before.Sent > long.MaxValue) return null;
        return new(id, (long)(after.Received - before.Received), (long)(after.Sent - before.Sent), seconds);
    }

    public Sample Read(TimeSpan interval, bool network, bool cpu, bool memory, IReadOnlySet<string>? selected = null)
    {
        long stamp = _clock.GetTimestamp();
        double seconds = _stamp is long last ? _clock.GetElapsedTime(last, stamp).TotalSeconds : 0;
        if (seconds <= 0 || seconds > 3 * interval.TotalSeconds) Reset();
        _stamp = stamp;
        var next = new Dictionary<string, Counter>(StringComparer.OrdinalIgnoreCase);
        var transfers = new List<Transfer>();
        if (network)
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (selected != null ? !selected.Contains(nic.Id) :
                    nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211)) continue;
                try
                {
                    var stats = nic.GetIPStatistics();
                    if (stats.BytesReceived < 0 || stats.BytesSent < 0) continue;
                    Counter current = new((ulong)stats.BytesReceived, (ulong)stats.BytesSent);
                    if (next.TryAdd(nic.Id, current) && _previous.TryGetValue(nic.Id, out var prior)
                        && Delta(nic.Id, prior, current, seconds) is Transfer delta) transfers.Add(delta);
                }
                catch (NetworkInformationException) { /* 接口可能在枚举后移除。 */ }
            }
        }
        _previous = next;
        double? busy = null;
        if (cpu && GetActiveProcessorGroupCount() == 1 && GetSystemTimes(out var idle, out var kernel, out var user))
        {
            if (_cpu is { } old && idle >= old.Idle && kernel >= old.Kernel && user >= old.User)
                busy = Busy(idle - old.Idle, kernel - old.Kernel, user - old.User);
            _cpu = (idle, kernel, user);
        }
        else _cpu = null;
        Memory status = new() { Length = (uint)Marshal.SizeOf<Memory>() };
        bool ok = memory && GlobalMemoryStatusEx(ref status) && status.Total > 0 && status.Available <= status.Total;
        return new(_clock.GetUtcNow(), busy, ok ? status.Total : null, ok ? status.Available : null, transfers.ToArray());
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Memory
    {
        public uint Length, Load;
        public ulong Total, Available;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref Memory status);
    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
}
