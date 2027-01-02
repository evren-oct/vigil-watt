using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.SystemTelemetry;
using static VigilWatt.App.Services.SystemTelemetryService;

using VigilWatt.App.Localization;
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
        int demand = _overlay != Overlay.None ? 0 : _mode switch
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
        "memory" => Strings.Current.Get("S_b85d5ea199") + SystemTelemetryService.Percent(Telemetry.Latest?.MemoryPercent),
        _ => "CPU " + SystemTelemetryService.Percent(Telemetry.Latest?.CpuPercent)
    };

    private void MetricChip(StackPanel strip, string key)
    {
        var label = Label("");
        var button = ActionButton(Strings.Current.Get("S_1937bbc90d"), () => Open(Mode.QuickSystem), label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, "IslandMetric-" + key);
        strip.Children.Add(button);
        _systemRefresh.Add(() =>
        {
            var value = App.Services.Settings.SystemMonitorEnabled ? MetricText(key) : Strings.Current.Get("S_7a0fcf6872");
            if (label.Text == value) return;
            label.Text = value;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, value);
        });
    }

    private void SystemSummary(bool full)
    {
        bool panel = _mode == Mode.Panel;
        string linkTitle = full ? Strings.Current.Get("S_c169c24d37") : Strings.Current.Get("S_faea8c1db9");
        void ShowDetails()
        {
            if (full)
            {
                TrayService.ShowMainWindow();
                App.Services.MainWindow?.SelectMenu("system");
            }
            else Open(Mode.Panel, 2);
        }
        Body.Children.Add(Pair(panel ? PanelTitle(full ? Strings.Current.Get("S_96b7d6ef28") : Strings.Current.Get("S_9c073bbfe1")) : Label(Strings.Current.Get("S_1c88f09624"), 15, true),
            panel ? PanelLink(linkTitle, ShowDetails) : ActionButton(linkTitle, ShowDetails)));
        if (!App.Services.Settings.SystemMonitorEnabled)
        {
            Body.Children.Add(Label(Strings.Current.Get("S_3e6a934b11")));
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
                cell.Children.Add(Muted(key switch { "cpu" => "CPU", "gpu" => "GPU", _ => Strings.Current.Get("S_7d8f8c37ec") }));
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
            var rates = Pair(Muted(Strings.Current.Get("S_ca97bbc64f")), Row(down, up));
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
        Line(() => Telemetry.Latest is { } s ? Strings.Current.Format("S_dfffdd3d97", s.At.LocalDateTime, Bytes(s.AvailableBytes), Bytes(s.TotalBytes)) : Strings.Current.Get("S_e8e939f31d"), 11);
        Line(() => App.Services.Settings.PillGpuPath == null ? Strings.Current.Get("S_3b036f048d") : Strings.Current.Get("S_ef11bdf82e"));
        Line(() => string.Join("\n", Telemetry.Cards.Select(p => $"{Telemetry.CardLabel(p.Key)}   {SystemTelemetryService.Percent(p.Value)}")), 11);
        Line(() => App.Services.Settings.SensorsEnabled ? Strings.Current.Get("S_32fe97a8ef") : Strings.Current.Get("S_4dea70dba0"));
        Line(() => App.Services.Settings.SensorsEnabled ? string.Join("\n", Telemetry.Sensors.Select(s =>
            $"{s.Device} · {s.Label}   {s.Display}")) : "");
        Line(() => Telemetry.SensorStatus, 11);
        Line(() => App.Services.Settings.RecordTraffic ? Strings.Current.Get("S_d342bd1da7") : Strings.Current.Get("S_f9aa75d00c"));
        Line(() =>
        {
            if (!App.Services.Settings.RecordTraffic) return "";
            var today = DateOnly.FromDateTime(DateTime.Today);
            return Strings.Current.Get("S_76357310ff") + (Telemetry.History.TryGetValue(today, out var day) ? Traffic(day) : "—") +
                Strings.Current.Get("S_f4311642b2") + (Telemetry.Months.TryGetValue((today.Year, today.Month), out var month) ? Traffic(month) : "—") +
                Strings.Current.Get("S_eb4680bafe") + (Telemetry.Coverage.Length == 0 ? "—" : Traffic(Telemetry.Lifetime));
        });
        Line(() => Telemetry.Coverage, 11);
        Line(() => Telemetry.Warning, 11);
    }

    private static string Traffic(TrafficLedger.Total total) => $"{Bytes(total.Rx)} / {Bytes(total.Tx)}";
    private static string Bytes(double? bytes) => Rate(bytes).Replace("/s", "");
}
