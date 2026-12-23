using VigilWatt.Core.Models;

namespace VigilWatt.Core.Plugins.Razer;

/// <summary>
/// 功 能： 雷蛇仅主轮询的协议通道，保持 Kraken 限频。
/// 2026/10/19 22:26:13 kaniu
/// 2026/12/23 15:31:38 agent（目录驱动重构）
/// </summary>
public sealed class RazerMainPollPlugin : RazerPluginBase
{
    protected override bool FastGroup => false;
    public override DeviceKind Kind => DeviceKind.Headset;
}
