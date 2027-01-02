using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using VigilWatt.App.Services;
using VigilWatt.Core.Models;
using Windows.UI.Text;

using VigilWatt.App.Localization;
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
        button.Click += (_, _) => { if (!_suppressClick) click(); };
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
        Body.Spacing = 12;
        Body.Margin = new Thickness(16);
        Viewport.ChangeView(null, 0, null, true);
        if (_positionNotice.Length > 0)
        {
            var notice = new InfoBar
            {
                IsOpen = true,
                Severity = InfoBarSeverity.Error,
                Title = Strings.Current.Get("S_d5f8a6f5c9"),
                Message = _positionNotice,
                IsClosable = true
            };
            notice.CloseButtonClick += (_, _) =>
            {
                _positionNotice = "";
                _noticeTimer.Stop();
                if (!_closed && _shown && !_dragging) Draw(false);
            };
            Body.Children.Add(notice);
        }
        if (_overlay == Overlay.Low) LowCard();
        else if (_overlay == Overlay.Update) UpdateCard();
        else switch (_mode)
        {
            case Mode.Capsule: Capsule(); break;
            case Mode.QuickDevice:
                var d = _selected ?? Preferred();
                if (d != null) { QuickDeviceRow(d); Details(d); }
                else Body.Children.Add(Label(Strings.Current.Get("S_9514487168")));
                Body.Children.Add(ActionButton(Strings.Current.Get("S_673800c1a4"), () => Open(Mode.Panel, 1)));
                break;
            case Mode.QuickSystem:
                Body.Children.Add(Label(Strings.Current.Get("S_9c073bbfe1"), 17));
                SystemSummary(false);
                Body.Children.Add(ActionButton(Strings.Current.Get("S_173c04f324"), () => Open(Mode.Panel, 2)));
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

    private static string Percent(DeviceStatus? d) => d is { IsOnline: false } ? Strings.Current.Get("Tray_Offline") :
        DeviceStatusFormatter.PercentText(d?.BatteryPercent, "—");

    private static Windows.UI.Color Tone(DeviceStatus? d) => d is { IsOnline: true }
        ? UiPalette.BatteryLevel(d.BatteryPercent, DeviceStatusFormatter.IsCharging(d.Charging)) : UiPalette.Offline;

    private void Capsule()
    {
        Body.Margin = new Thickness(8, 4, 8, 4);
        var strip = Row(ActionButton(Strings.Current.Get("S_eb90f9db7d"), () => Open(Mode.Panel), Logo()));
        strip.Spacing = 4;
        foreach (var key in Options.Mini ? new[] { "device" } : Options.Components)
        {
            if (key != "device") { MetricChip(strip, key); continue; }
            var number = Label("", 15, true);
            var icon = new ContentControl { MinWidth = 0, Padding = new Thickness(0) };
            var button = ActionButton(Strings.Current.Get("S_9c19c404d8"), () => { _selected = Preferred(); Open(Mode.QuickDevice); },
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
                AutomationProperties.SetName(button, Strings.Current.Format("S_807649bd6c", d?.DisplayName ?? Strings.Current.Get("S_6b14c67471"), value));
            });
            strip.Children.Add(button);
        }
        if (!Options.Mini && Options.Components.Length == 0)
            strip.Children.Add(ActionButton(Strings.Current.Get("S_95c408190f"), () => App.Services.MainWindow?.ShowIslandSettings()));
        if (!Options.Mini) strip.Children.Add(Glyph(Strings.Current.Get("S_41457ebc16"), "\uE70D", () => Open(Mode.Panel)));
        Body.Children.Add(new ScrollViewer
        {
            Content = strip, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, MinHeight = 34
        });
    }

    private TextBlock Muted(string text, int size = 12)
    {
        var label = Label(text, size);
        label.Style = (Style)Root.Resources["IslandMuted"];
        return label;
    }

    private static TextBlock PanelTitle(string text, int size = 14)
    {
        var label = Label(text, size);
        label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        return label;
    }

    private Border Rule() => new() { Style = (Style)Root.Resources["IslandLine"] };

    private Button PanelLink(string title, Action action)
    {
        var button = ActionButton(title, action, Muted(title));
        button.Padding = new Thickness(4, 2, 4, 2);
        button.MinHeight = 24;
        return button;
    }

    private void PanelView()
    {
        Body.Margin = new Thickness(16, 13, 16, 12);
        Body.Spacing = 7;
        Body.Children.Add(Pair(Row(Logo(), PanelTitle("VigilWatt Island", 15)), Row(
            Glyph(_pinned ? Strings.Current.Get("S_20590a6a7b") : Strings.Current.Get("S_d4b3f49cd2"), _pinned ? "\uE77A" : "\uE718", () => { _pinned = !_pinned; Draw(false); }),
            Glyph(Strings.Current.Get("S_d548e16a47"), "\uE713", () => App.Services.MainWindow?.ShowIslandSettings()),
            Glyph(Strings.Current.Get("S_afd4b78353"), "\uE70E", () => { _pinned = false; Open(Mode.Capsule); }))));
        var tabs = Row();
        tabs.Spacing = 17;
        string[] titles = [Strings.Current.Get("S_fea405f9b0"), Strings.Current.Get("S_e1506406a5"), Strings.Current.Get("S_1a1f6dff78"), Strings.Current.Get("S_f63415626c")];
        string[] glyphs = ["\uE80A", "\uE962", "\uE7F4", "\uECAA"];
        for (int i = 0; i < titles.Length; i++)
        {
            var tab = i;
            var caption = tab == _tab ? PanelTitle(titles[i], 13) : Muted(titles[i], 13);
            var content = Row(new FontIcon { Glyph = glyphs[i], FontSize = 15 }, caption);
            content.Spacing = 6;
            var item = ActionButton(titles[i], () => Open(Mode.Panel, tab), content);
            item.Padding = new Thickness(1, 4, 1, 7);
            item.BorderThickness = new Thickness(0);
            var indicator = new Border { Style = (Style)Root.Resources["IslandIndicator"],
                VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Opacity = tab == _tab ? 1 : 0 };
            tabs.Children.Add(new Grid { Children = { item, indicator } });
        }
        var baseline = Rule();
        baseline.VerticalAlignment = VerticalAlignment.Bottom;
        Body.Children.Add(new Grid { Children = { baseline, tabs } });
        if (_tab is 0 or 1)
        {
            Body.Children.Add(Pair(PanelTitle(_tab == 0 ? Strings.Current.Get("S_69e845a7c1") : Strings.Current.Get("S_e1506406a5")), Muted(Strings.Current.Format("S_b3ffb6e982", _devices.Length))));
            if (_devices.Length == 0) Body.Children.Add(Label(Strings.Current.Get("S_c7ead13028")));
            var list = new StackPanel { Spacing = 1 };
            Body.Children.Add(list);
            foreach (var device in _devices)
                list.Children.Add(PanelDeviceRow(device));
            if (_tab == 1 && Preferred() is { } selected) Details(selected);
            if (_tab == 0) PointerOverview();
        }
        if (_tab == 0) Body.Children.Add(Rule());
        if (_tab is 0 or 2) SystemSummary(_tab == 2);
        if (_tab == 3)
        {
            Body.Children.Add(Label(Strings.Current.Get("S_f63415626c"), 17));
            foreach (var feature in new[] { Strings.Current.Get("S_8d78799ecf"), Strings.Current.Get("S_94b7513ead"), Strings.Current.Get("S_6311d22e35") })
                Body.Children.Add(Pair(Label(feature), Label(Strings.Current.Get("S_1a462d56ad"), 11)));
        }
        Body.Children.Add(Rule());
        Body.Children.Add(Pair(Row(new FontIcon { Glyph = "\uEA18", FontSize = 13 }, Muted(Strings.Current.Get("S_afd0388dee"))),
            Row(PanelLink(Strings.Current.Get("S_12e4ccda58"), () => App.Services.MainWindow?.ShowAbout()),
                PanelLink(Strings.Current.Get("S_0bf034ca5e"), TrayService.ShowMainWindow))));
    }

    private Button PanelDeviceRow(DeviceStatus initial)
    {
        var name = PanelTitle("");
        var info = Muted("");
        foreach (var label in new[] { name, info })
        {
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        var icon = new Border { Style = (Style)Root.Resources["IslandTile"], Width = 30, Height = 30 };
        var labels = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { name, info } };
        var value = PanelTitle("");
        var fill = new Border { CornerRadius = new CornerRadius(1), HorizontalAlignment = HorizontalAlignment.Left };
        var battery = new Border { Width = 20, Height = 11, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3), Padding = new Thickness(1), Child = fill };
        var tip = new Border { Width = 2, Height = 5, CornerRadius = new CornerRadius(1) };
        var meter = Row(battery, tip);
        meter.Spacing = 1;
        var end = Row(meter, value, new FontIcon { Glyph = "\uE76C", FontSize = 12 });
        var grid = new Grid { ColumnSpacing = 9 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(labels, 1);
        Grid.SetColumn(end, 2);
        grid.Children.Add(icon);
        grid.Children.Add(labels);
        grid.Children.Add(end);
        var button = ActionButton(initial.DisplayName, () =>
        {
            _selected = _devices.FirstOrDefault(d => d.Id == initial.Id);
            Open(Mode.Panel, 1);
        }, grid);
        button.Padding = new Thickness(5);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        if (_tab == 1 && Preferred()?.Id == initial.Id)
            button.Background = ReleaseNotesView.Brush("CardBackgroundFillColorDefaultBrush");
        string? previous = null;
        Bind(() =>
        {
            var d = _devices.First(x => x.Id == initial.Id);
            var connection = DeviceConnectionInfo.Badge(d.Connection, d.Source, d.IsOnline);
            var subtitle = d.IsOnline ? Strings.Current.Format("S_43dee2ee9c", connection) : connection;
            var charge = d.IsOnline ? DeviceStatusFormatter.ChargeSuffix(d.Charging).Trim() : "";
            if (charge.Length > 0) subtitle = $"{charge} · {subtitle}";
            var resolved = DevicePresentation.ResolveIcon(d, App.Services.Settings);
            var stamp = $"{d.DisplayName}/{subtitle}/{Percent(d)}/{d.Charging}/{resolved}";
            if (stamp == previous) return;
            previous = stamp;
            name.Text = d.DisplayName;
            info.Text = subtitle;
            value.Text = Percent(d);
            var tone = Tone(d);
            icon.Child = App.Services.DeviceIcons.Scaled(resolved, tone, 18);
            meter.Visibility = d.IsOnline && d.BatteryPercent.HasValue ? Visibility.Visible : Visibility.Collapsed;
            battery.BorderBrush = tip.Background = fill.Background = UiPalette.Brush(tone);
            fill.Width = 16 * Math.Clamp((d.BatteryPercent ?? 0) / 100d, 0, 1);
            AutomationProperties.SetName(button, $"{name.Text} {subtitle} {value.Text}");
        });
        return button;
    }

    private void PointerOverview()
    {
        var grid = new Grid { ColumnSpacing = 12 };
        var tile = new Border { Style = (Style)Root.Resources["IslandTile"], Padding = new Thickness(12, 8, 12, 8), Child = grid };
        var fields = new Dictionary<PointerMetricKind, TextBlock>();
        foreach (var (kind, title) in new[] { (PointerMetricKind.Dpi, "DPI"), (PointerMetricKind.Level, Strings.Current.Get("S_ed77a68c9f")), (PointerMetricKind.Rate, Strings.Current.Get("S_b1b21ff68b")) })
        {
            var value = PanelTitle("", 15);
            fields.Add(kind, value);
            var cell = new StackPanel { Spacing = 2, Children = { Muted(title), value } };
            Grid.SetColumn(cell, grid.ColumnDefinitions.Count);
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(cell);
        }
        Bind(() =>
        {
            var preferred = Preferred()?.Id;
            var mouse = _devices.FirstOrDefault(d => d.IsOnline && d.Kind == DeviceKind.Mouse && d.Id == preferred)
                ?? _devices.FirstOrDefault(d => d.IsOnline && d.Kind == DeviceKind.Mouse);
            var values = mouse == null ? Array.Empty<PointerMetric>() : PointerTelemetryFormatter.Metrics(mouse, DateTimeOffset.Now);
            tile.Visibility = values.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var (kind, field) in fields)
                field.Text = values.FirstOrDefault(v => v.Kind == kind).Value ?? "—";
            if (mouse != null) ToolTipService.SetToolTip(tile, mouse.DisplayName);
        });
        Body.Children.Add(tile);
    }

    private void QuickDeviceRow(DeviceStatus initial)
    {
        var name = Label("", 17);
        var info = Label("", 11);
        var status = Label("", 22, true);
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
            App.Services.MainWindow?.ShowDevice(d?.Id);
        }, new Grid { Children = { grid, icon } });
        row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        string? previous = null;
        Bind(() =>
        {
            var d = _devices.First(x => x.Id == initial.Id);
            var connection = DeviceConnectionInfo.Badge(d.Connection, d.Source, d.IsOnline);
            var subtitle = d.IsOnline ? DeviceStatusFormatter.ChargeSuffix(d.Charging).Trim() : Strings.Current.Get("S_c599740114");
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
            description.Text = Strings.Current.Format("S_abd074c684", d.Source, d.Protocol, d.LastUpdated.LocalDateTime);
            var values = PointerTelemetryFormatter.DetailMetrics(d, DateTimeOffset.Now);
            var missing = new List<string>();
            if (d.Kind == DeviceKind.Mouse)
            {
                foreach (var (kind, cap, title) in new[]
                {
                    (PointerMetricKind.Dpi, DeviceCapability.DpiRead, "DPI"),
                    (PointerMetricKind.Level, DeviceCapability.DpiLevelRead, Strings.Current.Get("S_2cfe7e4072")),
                    (PointerMetricKind.Rate, DeviceCapability.RateRead, Strings.Current.Get("S_b1b21ff68b"))
                })
                {
                    if (values.Any(v => v.Kind == kind)) continue;
                    var state = d.Capabilities[cap] switch
                    {
                        CapabilityState.Unsupported => Strings.Current.Get("S_2746d99580"),
                        CapabilityState.Supported => Strings.Current.Get("S_1d88ff99ad"),
                        _ => Strings.Current.Get("S_76a2e875d9")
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
        Body.Children.Add(Pair(description, ActionButton(Strings.Current.Get("S_7be3a5a40b"), () => App.Services.MainWindow?.ShowDevice(device.Id))));
    }

    private void LowCard()
    {
        var d = _low[0];
        var number = Label(Percent(d), 32, true);
        number.Foreground = UiPalette.Brush(Tone(d));
        Body.Children.Add(Pair(Row(new FontIcon { Glyph = "\uEBA0", Foreground = number.Foreground }, Label(Strings.Current.Get("Tray_LowBatteryTitle"), 17, true)),
            Glyph(Strings.Current.Get("S_6c14bd7f6f"), "\uE711", Dismiss)));
        Body.Children.Add(Pair(Label(d.DisplayName + (_low.Length > 1 ? Strings.Current.Format("S_b175f97623", _low.Length) : "") + Strings.Current.Get("S_58bef14756"), 15), number));
        Body.Children.Add(Pair(Label(Strings.Current.Format("S_d8c0711ef9", App.Services.Settings.LowBatteryThreshold)),
            ActionButton(Strings.Current.Get("S_8686a751ec"), () =>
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
            UpdateStage.Downloading => Strings.Current.Get("Tray_UpdateDownloadingTitle"),
            UpdateStage.Applying => Strings.Current.Get("S_1aebd7a451"),
            UpdateStage.Failed => Strings.Current.Get("S_ec99e5c45d"),
            _ => Strings.Current.Get("S_ac217e4d1c")
        };
        Body.Children.Add(Pair(Row(Logo(), Label(title, 17, true)), Glyph(Strings.Current.Get("S_afd4b78353"), "\uE711", Dismiss)));
        Body.Children.Add(Label(u.Summary));
        if (u.Stage == UpdateStage.Downloading)
        {
            Body.Children.Add(_progressText = Label(""));
            Body.Children.Add(_progress = new ProgressBar());
            PaintProgress();
            return;
        }
        if (u.Stage == UpdateStage.Applying) return;
        var later = ActionButton(Strings.Current.Get("S_479fcc1cc0"), Dismiss);
        if (u.Stage == UpdateStage.Confirming)
        {
            long ticket = u.Ticket;
            var notes = ReleaseNotes.FromFeed(u.Notes, u.Version);
            if (ReleaseNotesView.BuildScrollable(notes, 240) is { } content) Body.Children.Add(content);
            Body.Children.Add(Label(Strings.Current.Get("S_e1fd9a1da1")));
            Body.Children.Add(Pair(later, ActionButton(Strings.Current.Get("S_f4df9977ea"), () => _ = u.InstallAsync(ticket), primary: true)));
        }
        else if (u.Stage == UpdateStage.Failed)
        {
            Body.Children.Add(Label(u.Message));
            Body.Children.Add(Pair(later, ActionButton(Strings.Current.Get("S_b8784c8dd5"), () => { Dismiss(); _ = u.CheckAsync(false); }, primary: true)));
        }
        else Body.Children.Add(Pair(later, ActionButton(Strings.Current.Get("S_2a55c0f908"), u.Details, primary: true)));
    }

    private void PaintProgress()
    {
        var u = _owner.Updates;
        _progress!.IsIndeterminate = u.Percent <= 0;
        _progress.Value = Math.Clamp(u.Percent, 0, 100);
        _progressText!.Text = u.Message;
    }

}
