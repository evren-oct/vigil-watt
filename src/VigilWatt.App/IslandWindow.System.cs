using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.SystemTelemetry;
using static VigilWatt.App.Services.SystemTelemetryService;

namespace VigilWatt.App;

/// <summary>
/// 功 能： 订阅系统监控发布的共享快照，仅可见组件声明采样需求。
/// 2026/12/29 23:36:36 agent
/// </summary>
public sealed partial class IslandWindow
{
    private static SystemTelemetryService Telemetry => App.Services.Telemetry;
    private readonly List<Action> _systemRefresh = new();
    private bool _watching, _enabled;

    private void WatchSystem()
    {
        int demand = _edgeHidden || _overlay != Overlay.None ? 0 : _mode switch
        {
            Mode.Capsule => IslandDemand.Capsule(Options),
            Mode.QuickSystem => 31,
            Mode.Panel when _tab == 0 => 31,
            Mode.Panel when _tab == 2 => 1023,
            _ => 0
        };
        if (demand == 0) { StopSystem(); return; }
        _enabled = App.Services.Settings.SystemMonitorEnabled;
        if (!_watching) Telemetry.Changed += RefreshSystem;
        _watching = true;
        Telemetry.SetIslandDemand(demand);
        RefreshSystem();
    }

    private void StopSystem()
    {
        if (!_watching) return;
        _watching = false;
        Telemetry.Changed -= RefreshSystem;
        Telemetry.SetIslandDemand(0);
    }

    private void RefreshSystem()
    {
        if (!_watching || !_shown) return;
        if (_enabled != App.Services.Settings.SystemMonitorEnabled)
        {
            DispatcherQueue.TryEnqueue(() => Draw(false));
            return;
        }
        foreach (var refresh in _systemRefresh) refresh();
    }

    internal static string MetricText(string key) => key switch
    {
        "network" => $"↓ {Rate(Telemetry.Latest?.Download)}  ↑ {Rate(Telemetry.Latest?.Upload)}",
        "gpu" => "GPU " + SystemTelemetryService.Percent(Telemetry.BusyGpu),
        "memory" => "内存 " + SystemTelemetryService.Percent(Telemetry.Latest?.MemoryPercent),
        _ => "CPU " + SystemTelemetryService.Percent(Telemetry.Latest?.CpuPercent)
    };

    private void MetricChip(StackPanel strip, string key)
    {
        var label = Label("");
        var button = ActionButton("快捷系统状态", () => Open(Mode.QuickSystem), label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, "IslandMetric-" + key);
        HoverTarget(button, Mode.QuickSystem);
        strip.Children.Add(button);
        _systemRefresh.Add(() =>
        {
            var value = App.Services.Settings.SystemMonitorEnabled ? MetricText(key) : "监控已关闭";
            if (label.Text == value) return;
            label.Text = value;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, value);
        });
    }

    private void SystemSummary(bool full)
    {
        bool panel = _mode == Mode.Panel;
        string linkTitle = full ? "打开系统监控" : "查看详情";
        void ShowDetails()
        {
            if (full)
            {
                TrayService.ShowMainWindow();
                App.Services.MainWindow?.SelectMenu("system");
            }
            else Open(Mode.Panel, 2);
        }
        Body.Children.Add(Pair(panel ? PanelTitle(full ? "系统实时状态" : "系统状态") : Label("系统监控", 15, true),
            panel ? PanelLink(linkTitle, ShowDetails) : ActionButton(linkTitle, ShowDetails)));
        if (!App.Services.Settings.SystemMonitorEnabled)
        {
            Body.Children.Add(Label("系统监控已关闭，可在主窗口的系统监控页开启。"));
            return;
        }
        var grid = new Grid { ColumnSpacing = 12 };
        foreach (string key in new[] { "cpu", "gpu", "memory" })
        {
            var text = panel ? PanelTitle("", 24) : Label("", 15, true);
            var bar = new ProgressBar { Height = 4 };
            var cell = new StackPanel { Spacing = panel ? 3 : 8 };
            var unit = Muted("%");
            if (panel)
            {
                cell.Children.Add(Muted(key switch { "cpu" => "CPU", "gpu" => "GPU", _ => "内存" }));
                var reading = Row(text, unit);
                reading.Spacing = 2;
                unit.VerticalAlignment = VerticalAlignment.Bottom;
                unit.Margin = new Thickness(0, 0, 0, 4);
                cell.Children.Add(reading);
            }
            else cell.Children.Add(text);
            cell.Children.Add(bar);
            Grid.SetColumn(cell, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(cell);
            _systemRefresh.Add(() =>
            {
                var n = key switch { "cpu" => Telemetry.Latest?.CpuPercent, "memory" => Telemetry.Latest?.MemoryPercent, _ => Telemetry.BusyGpu };
                string value = panel ? n?.ToString("0") ?? "—" : MetricText(key);
                if (text.Text == value) return;
                text.Text = value;
                if (panel) unit.Visibility = n.HasValue ? Visibility.Visible : Visibility.Collapsed;
                bar.Visibility = n.HasValue ? Visibility.Visible : Visibility.Collapsed;
                bar.Value = Math.Clamp(n ?? 0, 0, 100);
            });
        }
        Body.Children.Add(grid);
        void Line(Func<string> read, int size = 13)
        {
            var text = Label("", size);
            Body.Children.Add(text);
            _systemRefresh.Add(() =>
            {
                var value = read();
                if (text.Text != value) text.Text = value;
                text.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            });
        }
        if (panel)
        {
            var down = Label("", 12, true);
            var up = Label("", 12, true);
            var rates = Pair(Muted("实时网速"), Row(down, up));
            rates.Margin = new Thickness(0, 4, 0, 2);
            Body.Children.Add(rates);
            _systemRefresh.Add(() =>
            {
                down.Text = $"↓ {Rate(Telemetry.Latest?.Download)}";
                up.Text = $"↑ {Rate(Telemetry.Latest?.Upload)}";
            });
        }
        else Line(() => MetricText("network"));
        if (!full) return;
        Line(() => Telemetry.Latest is { } s ? $"采样于 {s.At.LocalDateTime:HH:mm:ss} · 可用内存 {Bytes(s.AvailableBytes)} / {Bytes(s.TotalBytes)}" : "等待有效采样", 11);
        Line(() => App.Services.Settings.PillGpuPath == null ? "GPU · 最忙引擎" : "GPU · 跟随指定显卡");
        Line(() => string.Join("\n", Telemetry.Cards.Select(p => $"{Telemetry.CardLabel(p.Key)}   {SystemTelemetryService.Percent(p.Value)}")), 11);
        Line(() => App.Services.Settings.SensorsEnabled ? "温度与功耗" : "温度与功耗 · 传感器未开启");
        Line(() => App.Services.Settings.SensorsEnabled ? string.Join("\n", Telemetry.Sensors.Select(s =>
            $"{s.Device} · {s.Label}   {s.Display}")) : "");
        Line(() => Telemetry.SensorStatus, 11);
        Line(() => App.Services.Settings.RecordTraffic ? "流量统计 · 下载 / 上传" : "流量记录未开启");
        Line(() =>
        {
            if (!App.Services.Settings.RecordTraffic) return "";
            var today = DateOnly.FromDateTime(DateTime.Today);
            return "今日  " + (Telemetry.History.TryGetValue(today, out var day) ? Traffic(day) : "—") +
                "\n本月  " + (Telemetry.Months.TryGetValue((today.Year, today.Month), out var month) ? Traffic(month) : "—") +
                "\n累计  " + (Telemetry.Coverage.Length == 0 ? "—" : Traffic(Telemetry.Lifetime));
        });
        Line(() => Telemetry.Coverage, 11);
        Line(() => Telemetry.Warning, 11);
    }

    private static string Traffic(TrafficLedger.Total total) => $"{Bytes(total.Rx)} / {Bytes(total.Tx)}";
    private static string Bytes(double? bytes) => Rate(bytes).Replace("/s", "");
}
