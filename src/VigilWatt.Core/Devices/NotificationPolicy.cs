using VigilWatt.Core.Models;

namespace VigilWatt.Core.Devices;

/// <summary>
/// 功 能： 校验延迟投递时的设备身份和有效低电状态。
/// 2026/12/29 23:28:53 agent
/// </summary>
public static class NotificationPolicy
{
    public static bool SameBody(DeviceStatus a, DeviceStatus b) =>
        a.Id == b.Id && a.Source == b.Source && a.SessionId == b.SessionId &&
        a.BodyGeneration == b.BodyGeneration && a.Reported == b.Reported && a.Usb == b.Usb;

    public static bool StillLow(DeviceStatus signal, DeviceStatus? now, int threshold, bool ignored) =>
        !ignored && threshold is > 0 and <= 80 && now is { IsOnline: true, BatteryPercent: int p } &&
        p >= 0 && p <= threshold && !DeviceStatusFormatter.IsChargingOrFull(now.Charging) &&
        SameBody(signal, now) && now.BatterySample >= signal.BatterySample;
}

public sealed class NotificationClock
{
    private long? _started;
    private long _remaining;
    public void Start(long now, int seconds)
    {
        _remaining = seconds * 1000L;
        _started = now;
    }

    public long Remaining(long now) => Math.Max(0, _remaining - (now - (_started ?? now)));

    public void Pause(long now)
    {
        _remaining = Remaining(now);
        _started = null;
    }

    public void Resume(long now) => _started ??= now;
}
