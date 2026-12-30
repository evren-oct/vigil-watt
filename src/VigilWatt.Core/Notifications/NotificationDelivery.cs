namespace VigilWatt.Core.Notifications;

/// <summary>
/// 功 能： 为一次更新确认绑定单次下载许可，拒绝旧控件的迟到动作。
/// 2026/12/29 23:38:20 agent
/// </summary>
public sealed class UpdateConfirmation
{
    private long _serial;
    private long _open;

    public long Begin() => _open = ++_serial;
    public void Cancel() => _open = 0;

    public bool Consume(long ticket, bool installed)
    {
        if (!installed || ticket == 0 || ticket != _open) return false;
        Cancel();
        return true;
    }
}

public enum Delivery { Manual, Wait, Island, System, Prompt }

public static class NotificationDelivery
{
    public static Delivery Update(int channel, bool quiet, bool visible, bool foreground) =>
        channel == 2 ? Delivery.Manual : quiet ? Delivery.Wait :
        channel == 0 && visible ? Delivery.Island :
        channel == 1 || !foreground ? Delivery.System : Delivery.Prompt;

    public static Delivery Battery(bool system, bool quiet, bool visible, bool protectedUpdate) =>
        !system && !quiet && visible && !protectedUpdate ? Delivery.Island : Delivery.System;
}
