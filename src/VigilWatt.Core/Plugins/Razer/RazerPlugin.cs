using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Razer;

/// <summary>
/// 功 能： 雷蛇支持快速发现的协议通道。
/// 2026/10/24 23:45:00 imx1n；2026/10/25 16:21:49 Mzood
/// 2026/12/23 15:31:38 agent（目录驱动重构）
/// </summary>
public sealed class RazerPlugin : RazerPluginBase
{
    protected override bool FastGroup => true;
    public override DeviceKind Kind => DeviceKind.Mouse;
    protected override OfflinePolicy Offline { get; } = new() { Confirm = TimeSpan.FromSeconds(6), CountPollFailures = false };
}
