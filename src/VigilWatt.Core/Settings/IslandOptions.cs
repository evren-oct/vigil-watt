using System.Text.Json;
using System.Text.Json.Serialization;

namespace VigilWatt.Core.Settings;

public enum IslandHideStyle { Brand, Strip, Invisible }
public enum IslandDeviceMode { Multiple, Preferred, Lowest, Rotate }

/// <summary>
/// 功 能： 校验独立桌面岛配置并保留未来版本字段。
/// 2026/12/29 23:28:53 agent
/// </summary>
public sealed record IslandOptions
{
    public bool Enabled { get; init; }
    public bool Mini { get; init; }
    public bool AutoHide { get; init; } = true;
    public IslandHideStyle HideStyle { get; init; }
    public IslandDeviceMode DeviceMode { get; init; }
    public int DeviceLimit { get; init; } = 3;
    public int RotateSeconds { get; init; } = 10;
    public int WakeMs { get; init; } = 150;
    public int HoverMs { get; init; } = 330;
    public int CollapseMs { get; init; } = 400;
    public int HideMs { get; init; } = 1000;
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
    public string ScreenLabel { get; init; } = "";
    public IslandPositionMode PositionMode { get; init; } = IslandPositionMode.Free;
    public IslandFixedPosition FixedPosition { get; init; } = IslandFixedPosition.Top;
    public IslandSnapAnchor Anchor { get; init; } = IslandSnapAnchor.Top;
    public double PositionX { get; init; }
    public double PositionY { get; init; } = 8;
    public bool RememberPosition { get; init; } = true;
    public bool LockPosition { get; init; }
    public bool SnapEdges { get; init; } = true;
    public bool? EdgeDocked { get; init; }
    public double SnapDistance { get; init; } = 16;
    public double EdgeGap { get; init; } = 8;
    public double DragThreshold { get; init; } = 6;
    public IslandExpandDirection ExpandDirection { get; init; } = IslandExpandDirection.Auto;
    public bool CrossMonitor { get; init; } = true;
    public string Preferred { get; init; } = "";
    public static IReadOnlyList<string> Keys { get; } = ["device", "cpu", "gpu", "memory", "network"];
    public string[] Components { get; init; } = ["device"];
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; init; }

    // 别名与读数变化不应让常规胶囊换位。未知电量排在真实 0% 之后。
    public string[] CapsuleIds(IEnumerable<Models.DeviceStatus> devices, int rotation, out int extra)
    {
        var online = devices.Where(d => d.IsOnline && d.Source != Models.DeviceSource.System)
            .OrderByDescending(d => d.Id == Preferred).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray();
        extra = 0;
        if (online.Length == 0) return [];
        if (Mini || DeviceMode == IslandDeviceMode.Preferred) return [online[0].Id];
        if (DeviceMode == IslandDeviceMode.Rotate) return [online[rotation % online.Length].Id];
        if (DeviceMode == IslandDeviceMode.Lowest)
            return [online.OrderBy(d => d.BatteryPercent ?? int.MaxValue).First().Id];
        extra = Math.Max(0, online.Length - DeviceLimit);
        return online.Take(DeviceLimit).Select(d => d.Id).ToArray();
    }

    public IslandOptions Normalize() => this with
    {
        HideStyle = Enum.IsDefined(HideStyle) ? HideStyle : IslandHideStyle.Brand,
        DeviceMode = Enum.IsDefined(DeviceMode) ? DeviceMode : IslandDeviceMode.Multiple,
        DeviceLimit = Math.Clamp(DeviceLimit, 1, 3),
        RotateSeconds = Math.Clamp(RotateSeconds, 5, 60),
        WakeMs = Math.Clamp(WakeMs, 50, 1000),
        HoverMs = Math.Clamp(HoverMs, 100, 2000),
        CollapseMs = Math.Clamp(CollapseMs, 100, 2000),
        HideMs = Math.Clamp(HideMs, 300, 5000),
        Opacity = Math.Clamp(Opacity, 72, 100),
        Scale = Math.Clamp((int)Math.Round(Scale / 5d), 17, 25) * 5,
        Seconds = Seconds is 5 or 15 ? Seconds : 8,
        Theme = Theme is 1 or 2 ? Theme : 0,
        UpdateChannel = UpdateChannel is 1 or 2 ? UpdateChannel : 0,
        Screen = string.IsNullOrWhiteSpace(Screen) ? ":primary:" : Screen,
        ScreenLabel = ScreenLabel ?? "",
        PositionMode = Enum.IsDefined<IslandPositionMode>(PositionMode) ? PositionMode : IslandPositionMode.Free,
        FixedPosition = Enum.IsDefined<IslandFixedPosition>(FixedPosition) ? FixedPosition : IslandFixedPosition.Top,
        Anchor = NormalizeAnchor(Anchor),
        PositionX = FiniteOr(PositionX, 0),
        PositionY = FiniteOr(PositionY, 8),
        SnapDistance = Math.Clamp(FiniteOr(SnapDistance, 16), 0, 64),
        EdgeGap = Math.Clamp(FiniteOr(EdgeGap, 8), 0, 64),
        DragThreshold = Math.Clamp(FiniteOr(DragThreshold, 6), 0, 32),
        ExpandDirection = Enum.IsDefined<IslandExpandDirection>(ExpandDirection) ? ExpandDirection : IslandExpandDirection.Auto,
        Preferred = Preferred ?? "",
        Components = (Components ?? ["device"]).Where(k => Keys.Contains(k)).Distinct().ToArray()
    };

    private static double FiniteOr(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;

    private static IslandSnapAnchor NormalizeAnchor(IslandSnapAnchor anchor)
    {
        const IslandSnapAnchor allowed = IslandSnapAnchor.Top | IslandSnapAnchor.Bottom |
            IslandSnapAnchor.Left | IslandSnapAnchor.Right;
        var result = anchor & allowed;
        if ((result & IslandSnapAnchor.Top) != 0 && (result & IslandSnapAnchor.Bottom) != 0)
            result &= ~(IslandSnapAnchor.Top | IslandSnapAnchor.Bottom);
        if ((result & IslandSnapAnchor.Left) != 0 && (result & IslandSnapAnchor.Right) != 0)
            result &= ~(IslandSnapAnchor.Left | IslandSnapAnchor.Right);
        return result;
    }
}
