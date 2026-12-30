using System.Text.Json;
using System.Text.Json.Serialization;

namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 校验独立桌面岛配置并保留未来版本字段。
/// 2026/12/29 23:28:53 agent
/// </summary>
public sealed record IslandOptions
{
    public bool Enabled { get; init; }
    public bool Mini { get; init; }
    public bool Hover { get; init; } = true;
    public bool Quiet { get; init; } = true;
    public bool ReduceMotion { get; init; }
    public int Opacity { get; init; } = 92;
    public int Scale { get; init; } = 100;
    public int Seconds { get; init; } = 8;
    public int Theme { get; init; }
    public bool SystemBatteryAlert { get; init; }
    public int UpdateChannel { get; init; }
    public string Screen { get; init; } = ":primary:";
    public string Preferred { get; init; } = "";
    public static IReadOnlyList<string> Keys { get; } = ["device", "cpu", "gpu", "memory", "network"];
    public string[] Components { get; init; } = ["device"];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    public IslandOptions Normalize() => this with
    {
        Opacity = Math.Clamp(Opacity, 72, 100),
        Scale = Math.Clamp((int)Math.Round(Scale / 5d), 17, 25) * 5,
        Seconds = Seconds is 5 or 15 ? Seconds : 8,
        Theme = Theme is 1 or 2 ? Theme : 0,
        UpdateChannel = UpdateChannel is 1 or 2 ? UpdateChannel : 0,
        Screen = string.IsNullOrWhiteSpace(Screen) ? ":primary:" : Screen,
        Preferred = Preferred ?? "",
        Components = (Components ?? ["device"]).Where(k => Keys.Contains(k)).Distinct().ToArray()
    };
}
