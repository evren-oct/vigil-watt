using System.Collections.Concurrent;

namespace VigilWatt.Core.Devices;

/// <summary>
/// 功 能： 为设备状态发布保留单调 HID 会话代次，拒绝旧任务迟到回调。
/// 2026/12/21 22:30:00 20211
/// </summary>
internal sealed class DeviceSessionRegistry
{
    private readonly ConcurrentDictionary<string, long> _latest = new(StringComparer.Ordinal);

    public bool Accept(string deviceId, long sessionId)
    {
        if (sessionId <= 0) return true;
        while (true)
        {
            long current = _latest.GetOrAdd(deviceId, sessionId);
            if (sessionId < current) return false;
            if (sessionId == current) return true;
            if (_latest.TryUpdate(deviceId, sessionId, current)) return true;
        }
    }
}
