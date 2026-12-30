using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VigilWatt.App.Services;
using VigilWatt.Core.Models;
using Windows.UI.Text;

namespace VigilWatt.App;

/// <summary>
/// 功 能： 组装桌面岛的五种原生视图并局部刷新遥测。
/// 2026/12/29 23:34:44 agent
/// </summary>
public sealed partial class IslandWindow
{
    private readonly List<Action> _refresh = new();
    private ProgressBar? _progress;
    private TextBlock? _progressText;
    internal static Image Logo() => new()
    {
        Width = 28, Height = 28,
        Source = new SvgImageSource(new Uri("ms-appx:///Assets/island-k2.svg"))
    };

    private static TextBlock Label(string text, int size = 13, bool bold = false) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = new FontWeight { Weight = (ushort)(bold ? 700 : size == 17 ? 500 : 400) },
        VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    private static Grid Pair(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private Button ActionButton(string name, Action click, object? content = null, bool primary = false)
    {
        var button = new Button
        {
            Content = content ?? Label(name), Padding = new Thickness(8, 4, 8, 4),
            CornerRadius = new CornerRadius(8), MinWidth = 0,
            Style = (Style)Root.Resources[primary ? "IslandPrimary" : "IslandAction"]
        };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private Button Glyph(string name, string code, Action action) =>
        ActionButton(name, action, new FontIcon { Glyph = code, FontSize = 15 });

    private void Render()
    {
        _systemRefresh.Clear();
        _refresh.Clear();
        _progress = null;
        _progressText = null;
        Body.Children.Clear();
        Body.Margin = new Thickness(16);
        Viewport.ChangeView(null, 0, null, true);
        if (_overlay == Overlay.Low) LowCard();
        else if (_overlay == Overlay.Update) UpdateCard();
        else switch (_mode)
        {
            case Mode.Capsule: Capsule(); break;
            case Mode.QuickDevice:
                var d = _selected ?? Preferred();
                if (d != null) { DeviceRow(d, true); Details(d); }
                else Body.Children.Add(Label("未检测到设备"));
                Body.Children.Add(ActionButton("查看全部设备 ›", () => Open(Mode.Panel, 1)));
                break;
            case Mode.QuickSystem:
                Body.Children.Add(Label("系统状态", 17));
                SystemSummary(false);
                Body.Children.Add(ActionButton("打开系统面板 ›", () => Open(Mode.Panel, 2)));
                break;
            case Mode.Panel: PanelView(); break;
        }
    }

    private DeviceStatus? Preferred() => _selected ?? _devices.FirstOrDefault(d => d.Id == Options.Preferred)
        ?? _devices.FirstOrDefault(d => d.IsOnline) ?? _devices.FirstOrDefault();

    private void Bind(Action update)
    {
        update();
        _refresh.Add(update);
    }

    private static string Percent(DeviceStatus? d) => d is { IsOnline: false } ? "离线" :
        DeviceStatusFormatter.PercentText(d?.BatteryPercent, "—");

    private static Windows.UI.Color Tone(DeviceStatus? d) => d is { IsOnline: true }
        ? UiPalette.BatteryLevel(d.BatteryPercent, DeviceStatusFormatter.IsCharging(d.Charging)) : UiPalette.Offline;

    private void Capsule()
    {
        Body.Margin = new Thickness(8, 4, 8, 4);
        var strip = Row(ActionButton("展开概览", () => Open(Mode.Panel), Logo()));
        strip.Spacing = 4;
        foreach (var key in Options.Mini ? new[] { "device" } : Options.Components)
        {
            if (key != "device") { MetricChip(strip, key); continue; }
            var number = Label("", 15, true);
            var icon = new ContentControl { MinWidth = 0, Padding = new Thickness(0) };
            var button = ActionButton("快捷设备", () => { _selected = Preferred(); Open(Mode.QuickDevice); },
                Options.Mini ? number : Row(icon, number));
            AutomationProperties.SetAutomationId(button, "IslandDevice");
            string? previous = null;
            Bind(() =>
            {
                var d = Preferred();
                var value = Percent(d) + (d is { IsOnline: true, Charging: ChargingState.Charging } ? " ⚡" : "");
                var stamp = $"{d?.Id}/{value}/{d?.Charging}/{d?.DisplayName}/{d?.Kind}/" +
                    (d == null ? "" : DevicePresentation.ResolveIcon(d, App.Services.Settings).ToString());
                if (stamp == previous) return;
                previous = stamp;
                number.Text = value;
                if (d != null && !Options.Mini) icon.Content = App.Services.DeviceIcons.Scaled(
                    DevicePresentation.ResolveIcon(d, App.Services.Settings), Tone(d), 20);
                else icon.Content = null;
                number.Foreground = UiPalette.Brush(Tone(d));
                AutomationProperties.SetName(button, $"{d?.DisplayName ?? "无设备"} {value}，查看设备");
            });
            strip.Children.Add(button);
        }
        if (!Options.Mini && Options.Components.Length == 0)
            strip.Children.Add(ActionButton("选择显示项目", () => App.Services.MainWindow?.ShowIslandSettings()));
        if (!Options.Mini) strip.Children.Add(Glyph("展开面板", "\uE70D", () => Open(Mode.Panel)));
        Body.Children.Add(new ScrollViewer
        {
            Content = strip, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, MinHeight = 34
        });
    }

    private void PanelView()
    {
        Body.Children.Add(Pair(Row(Logo(), Label("VigilWatt", 17, true)), Row(
            Glyph(_pinned ? "取消固定" : "固定", _pinned ? "\uE77A" : "\uE718", () => { _pinned = !_pinned; Draw(false); }),
            Glyph("灵动岛设置", "\uE713", () => App.Services.MainWindow?.ShowIslandSettings()),
            Glyph("收起", "\uE70E", () => { _pinned = false; Open(Mode.Capsule); }))));
        var tabs = Row();
        string[] titles = ["概览", "设备", "系统", "未来扩展"];
        for (int i = 0; i < titles.Length; i++)
        {
            var tab = i;
            var item = ActionButton(titles[i], () => Open(Mode.Panel, tab), Label(titles[i], 13, tab == _tab));
            if (tab == _tab)
            {
                item.BorderThickness = new Thickness(0, 0, 0, 2);
                item.BorderBrush = ReleaseNotesView.Brush("AccentButtonBackground");
            }
            tabs.Children.Add(item);
        }
        Body.Children.Add(tabs);
        if (_tab is 0 or 1)
        {
            Body.Children.Add(Pair(Label("外设状态", 15, true), Label($"{_devices.Length} 台", 11)));
            if (_devices.Length == 0) Body.Children.Add(Label("未检测到设备，连接受支持的设备后将显示状态。"));
            foreach (var device in _devices)
            {
                DeviceRow(device, false);
                if (_tab == 1 && device.Id == _selected?.Id) Details(device);
            }
        }
        if (_tab is 0 or 2) SystemSummary(_tab == 2);
        if (_tab == 3)
        {
            Body.Children.Add(Label("未来扩展", 17));
            foreach (var feature in new[] { "媒体控制", "系统通知", "日程与快捷入口" })
                Body.Children.Add(Pair(Label(feature), Label("规划中", 11)));
        }
        Body.Children.Add(Pair(ActionButton("打开 VigilWatt", TrayService.ShowMainWindow),
            ActionButton("关于与更新", () => App.Services.MainWindow?.ShowAbout())));
    }

    private void DeviceRow(DeviceStatus initial, bool quick)
    {
        var name = Label("", quick ? 17 : 15);
        var info = Label("", 11);
        var status = Label("", quick ? 22 : 15, true);
        var icon = new ContentControl { Width = 32, Padding = new Thickness(0) };
        var gauge = new ProgressBar { Width = 64, Height = 4 };
        var badge = Label("", 11);
        var chip = new Border { Child = badge, CornerRadius = new CornerRadius(10), Padding = new Thickness(8,0,8,0), Height = 20 };
        var text = new StackPanel { Spacing = 4, Children = { name, info } };
        var end = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { status, gauge } };
        var grid = Pair(Pair(text, chip), end);
        grid.Margin = new Thickness(40, 0, 0, 0);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        var row = ActionButton(initial.DisplayName, () =>
        {
            var d = _devices.FirstOrDefault(x => x.Id == initial.Id);
            if (quick) App.Services.MainWindow?.ShowDevice(d?.Id);
            else { _selected = d; Open(Mode.Panel, 1); }
        }, new Grid { Children = { grid, icon } });
        row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        string? previous = null;
        Bind(() =>
        {
            var d = _devices.First(x => x.Id == initial.Id);
            var connection = DeviceConnectionInfo.Badge(d.Connection, d.Source, d.IsOnline);
            var subtitle = d.IsOnline ? DeviceStatusFormatter.ChargeSuffix(d.Charging).Trim() : "已离线";
            var summary = d.IsOnline ? PointerTelemetryFormatter.Summary(d, DateTimeOffset.Now) : null;
            var detail = string.Join(" · ", new[] { subtitle, summary }.Where(s => !string.IsNullOrEmpty(s)));
            var stamp = $"{d.DisplayName}/{connection}/{detail}/{Percent(d)}/{d.Kind}/{d.Charging}/{DevicePresentation.ResolveIcon(d, App.Services.Settings)}";
            if (previous == stamp) return;
            previous = stamp;
            name.Text = d.DisplayName;
            info.Text = detail;
            info.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var color = Tone(d);
            icon.Content = App.Services.DeviceIcons.Scaled(DevicePresentation.ResolveIcon(d, App.Services.Settings), color, 28);
            var source = d.IsOnline ? UiPalette.ConnectionTag(d.Connection, d.Source) : UiPalette.Offline;
            chip.Background = UiPalette.Brush(UiPalette.Tint(source));
            badge.Foreground = UiPalette.Brush(source);
            badge.Text = connection;
            status.Text = Percent(d);
            gauge.Foreground = UiPalette.Brush(color);
            gauge.Visibility = d.IsOnline && d.BatteryPercent.HasValue ? Visibility.Visible : Visibility.Collapsed;
            gauge.Value = d.BatteryPercent ?? 0;
            AutomationProperties.SetName(row, $"{name.Text} {connection} {detail} {status.Text}");
        });
        Body.Children.Add(row);
    }

    private void Details(DeviceStatus device)
    {
        var description = Label("", 11);
        var metrics = new StackPanel { Spacing = 8 };
        string? previous = null;
        Bind(() =>
        {
            var d = _devices.First(x => x.Id == device.Id);
            description.Text = $"{d.Source} · {d.Protocol} · 更新于 {d.LastUpdated.LocalDateTime:HH:mm:ss}";
            var values = PointerTelemetryFormatter.DetailMetrics(d, DateTimeOffset.Now);
            var missing = new List<string>();
            if (d.Kind == DeviceKind.Mouse)
            {
                foreach (var (kind, cap, title) in new[]
                {
                    (PointerMetricKind.Dpi, DeviceCapability.DpiRead, "DPI"),
                    (PointerMetricKind.Level, DeviceCapability.DpiLevelRead, "档位"),
                    (PointerMetricKind.Rate, DeviceCapability.RateRead, "回报率")
                })
                {
                    if (values.Any(v => v.Kind == kind)) continue;
                    var state = d.Capabilities[cap] switch
                    {
                        CapabilityState.Unsupported => "不适用",
                        CapabilityState.Supported => "暂无读数",
                        _ => "待验证"
                    };
                    missing.Add($"{title} · {state}");
                }
            }
            var stamp = string.Join("|", values) + string.Join("|", missing);
            if (stamp == previous) return;
            previous = stamp;
            metrics.Children.Clear();
            if (missing.Count != 0) metrics.Children.Add(Label(string.Join("    ", missing), 11));
            foreach (var metric in values)
            {
                var title = Label(metric.Label);
                title.Foreground = UiPalette.Brush(metric.IsKnown ? UiPalette.Metric(metric.Kind) : UiPalette.Offline);
                metrics.Children.Add(Pair(title, Label(metric.Value, 15, true)));
                metrics.Children.Add(Label(metric.Note, 11));
            }
        });
        Body.Children.Add(metrics);
        Body.Children.Add(Pair(description, ActionButton("设备详情", () => App.Services.MainWindow?.ShowDevice(device.Id))));
    }

    private void LowCard()
    {
        var d = _low[0];
        var number = Label(Percent(d), 32, true);
        number.Foreground = UiPalette.Brush(Tone(d));
        Body.Children.Add(Pair(Row(new FontIcon { Glyph = "\uEBA0", Foreground = number.Foreground }, Label("电量不足", 17, true)),
            Glyph("关闭", "\uE711", Dismiss)));
        Body.Children.Add(Pair(Label(d.DisplayName + (_low.Length > 1 ? $" 等 {_low.Length} 台" : "") + "，请及时充电", 15), number));
        Body.Children.Add(Pair(Label($"提醒阈值 {App.Services.Settings.LowBatteryThreshold}%"),
            ActionButton("查看设备", () =>
            {
                var id = _low.Length == 1 ? _owner.CurrentLow(d)?.Id : null;
                Dismiss();
                App.Services.MainWindow?.ShowDevice(id);
            }, primary: true)));
    }

    private void UpdateCard()
    {
        var u = _owner.Updates;
        var title = u.Stage switch
        {
            UpdateStage.Downloading => "正在下载更新",
            UpdateStage.Applying => "下载完成，正在重启",
            UpdateStage.Failed => "更新失败",
            _ => "发现新版本"
        };
        Body.Children.Add(Pair(Row(Logo(), Label(title, 17, true)), Glyph("收起", "\uE711", Dismiss)));
        Body.Children.Add(Label(u.Summary));
        if (u.Stage == UpdateStage.Downloading)
        {
            Body.Children.Add(_progressText = Label(""));
            Body.Children.Add(_progress = new ProgressBar());
            PaintProgress();
            return;
        }
        if (u.Stage == UpdateStage.Applying) return;
        var later = ActionButton("稍后", Dismiss);
        if (u.Stage == UpdateStage.Confirming)
        {
            long ticket = u.Ticket;
            var notes = ReleaseNotes.FromFeed(u.Notes, u.Version);
            if (ReleaseNotesView.BuildScrollable(notes, 240) is { } content) Body.Children.Add(content);
            Body.Children.Add(Label("安装完成后应用会自动重启"));
            Body.Children.Add(Pair(later, ActionButton("下载并安装", () => _ = u.InstallAsync(ticket), primary: true)));
        }
        else if (u.Stage == UpdateStage.Failed)
        {
            Body.Children.Add(Label(u.Message));
            Body.Children.Add(Pair(later, ActionButton("重试", () => { Dismiss(); _ = u.CheckAsync(false); }, primary: true)));
        }
        else Body.Children.Add(Pair(later, ActionButton("查看更新", u.Details, primary: true)));
    }

    private void PaintProgress()
    {
        var u = _owner.Updates;
        _progress!.IsIndeterminate = u.Percent <= 0;
        _progress.Value = Math.Clamp(u.Percent, 0, 100);
        _progressText!.Text = u.Message;
    }

}
