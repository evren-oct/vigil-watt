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
    private DateTimeOffset? _wall;
    private TimeSpan _offset, _previousInterval;
    private readonly Func<IReadOnlySet<string>?, IEnumerable<(string Id, string Name, Counter Value)>> _interfaces;
    private (ulong Idle, ulong Kernel, ulong User)? _cpu;

    public SystemSampler(TimeProvider? clock = null,
        Func<IReadOnlySet<string>?, IEnumerable<(string Id, string Name, Counter Value)>>? interfaces = null)
    {
        _clock = clock ?? TimeProvider.System;
        _interfaces = interfaces ?? Interfaces;
    }

    public static bool Fresh(long now, long started, long periodMs) =>
        now >= started && now - started < 3 * periodMs;

    public void Reset()
    {
        _stamp = null;
        _wall = null;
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
        var now = _clock.GetUtcNow();
        var offset = _clock.LocalTimeZone.GetUtcOffset(now);
        // 先完成枚举，失败时保留同一时刻的计数和时间戳。
        var next = new Dictionary<string, Counter>(StringComparer.OrdinalIgnoreCase);
        if (network)
            foreach (var nic in _interfaces(selected)) next.TryAdd(nic.Id, nic.Value);
        if (seconds <= 0 || seconds > 3 * _previousInterval.TotalSeconds || offset != _offset ||
            (_wall is { } lastWall && Math.Abs((now - lastWall).TotalSeconds - seconds) > 1)) Reset();
        var transfers = new List<Transfer>();
        foreach (var (id, current) in next)
            if (_previous.TryGetValue(id, out var prior) &&
                Delta(id, prior, current, seconds) is Transfer delta) transfers.Add(delta);
        _previousInterval = interval;
        _wall = now;
        _offset = offset;
        _stamp = stamp;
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
        return new(now, busy, ok ? status.Total : null, ok ? status.Available : null, transfers.ToArray());
    }

    // Windows SDK netioapi.h · MIB_IF_ROW2 (x64). Unused fields remain in native storage.
    [StructLayout(LayoutKind.Explicit, Size = 1352)]
    private struct IfRow
    {
        [FieldOffset(0)] public ulong Luid;
        [FieldOffset(12)] public Guid Id;
        [FieldOffset(1128)] public uint Type;
        [FieldOffset(1152)] public byte Flags;
        [FieldOffset(1156)] public uint Status;
        [FieldOffset(1208)] public ulong Received;
        [FieldOffset(1280)] public ulong Sent;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint ConvertInterfaceGuidToLuid(in Guid id, out ulong luid);
    [DllImport("iphlpapi.dll")]
    private static extern uint GetIfEntry2(ref IfRow row);

    public static IEnumerable<(string Id, string Name, Counter Value)> Interfaces(IReadOnlySet<string>? selected = null)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!Guid.TryParse(nic.Id, out var id) || ConvertInterfaceGuidToLuid(in id, out var luid) != 0) continue;
            var row = new IfRow { Luid = luid };
            if (GetIfEntry2(ref row) != 0 || row.Id != id || row.Status != 1 || row.Type == 24) continue;
            if (selected != null ? !selected.Contains(nic.Id) :
                (row.Flags & 3) != 1 || row.Type is not (6 or 71)) continue;
            yield return (nic.Id, nic.Name, new(row.Received, row.Sent));
        }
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
