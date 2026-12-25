namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 一条已登记的 HID 设备（VID:PID），供后台扫描只匹配已知设备。
/// 2026/12/20 12:20:00 20211
/// </summary>
public sealed class RegisteredHidDevice
{
    /// <summary>登记时的显示名，便于在 settings.json 里辨认。</summary>
    public string Name { get; set; } = "";

    public DateTimeOffset RegisteredAt { get; set; }
}
