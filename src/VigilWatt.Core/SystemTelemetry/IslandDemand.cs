using VigilWatt.Core.Settings;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 将可见组件转换成共享采样需求，保持贴片配置独立。
/// 2026/12/29 23:36:36 agent
/// </summary>
public static class IslandDemand
{
    public static int Capsule(IslandOptions options) => !options.Enabled || options.Mini ? 0 :
        options.Components.Aggregate(0, (mask, item) => mask | (item switch
        {
            "cpu" => 4, "memory" => 8, "network" => 3, "gpu" => 16, _ => 0
        }));

    public static int Combine(AppSettings settings, bool page, int island) => !settings.SystemMonitorEnabled ? 0 :
        settings.ActiveMetrics | ((island | (page ? 1023 : 0)) &
            (31 | (settings.RecordTraffic ? 32 : 0) | (settings.SensorsEnabled ? 960 : 0)));
}
