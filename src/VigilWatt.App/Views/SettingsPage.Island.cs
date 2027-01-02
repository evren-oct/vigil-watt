using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VigilWatt.App.Services;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 使用实时快照预览桌面显示并编辑灵动岛及通知偏好。
/// 2026/12/29 23:34:44 agent
/// </summary>
public sealed partial class SettingsPage
{
    private DispatcherQueueTimer? _delay;
    private Action? _pending;
    private Border? _sample;
    private TextBlock? _sampleText;
    private bool _draggingSlider;

    private void Flush()
    {
        _delay?.Stop();
        var save = _pending;
        _pending = null;
        save?.Invoke();
    }

    private static Grid Scene(TextBlock content, string section, bool compact = false)
    {
        var grid = new Grid { MinHeight = 96, CornerRadius = new CornerRadius(12), Padding = new Thickness(10) };
        if (compact)
        {
            grid.MinHeight = grid.Height = 48;
            grid.Padding = new Thickness(3);
            content.TextAlignment = TextAlignment.Center;
            content.MaxLines = 2;
            content.TextTrimming = TextTrimming.CharacterEllipsis;
        }
        if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
        {
            grid.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Windows.UI.Color.FromArgb(255, 151, 189, 251) },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(255, 221, 241, 255), Offset = .5 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(255, 139, 221, 208), Offset = 1 }
                }
            };
            grid.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Stretch = Stretch.Fill, Opacity = .32, IsHitTestVisible = false,
                Fill = new SolidColorBrush(Microsoft.UI.Colors.White),
                Data = new PathGeometry { Figures = { new PathFigure
                {
                    StartPoint = new(0, 66), IsClosed = true,
                    Segments =
                    {
                        new BezierSegment { Point1 = new(150, -65), Point2 = new(360, 135), Point3 = new(600, 20) },
                        new BezierSegment { Point1 = new(350, 180), Point2 = new(180, 0), Point3 = new(0, 90) }
                    }
                } } }
            });
        }
        var card = new Border
        {
            Style = (Style)Application.Current.Resources["AppCardPaddedStyle"],
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(22), Padding = new Thickness(16, 9, 16, 9), Child = content
        };
        if (section == Island)
        {
            card.Child = null;
            var strip = new Grid { ColumnSpacing = 8 };
            strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            strip.ColumnDefinitions.Add(new ColumnDefinition());
            strip.Children.Add(IslandWindow.Logo());
            Grid.SetColumn(content, 1);
            strip.Children.Add(content);
            card.Child = strip;
            card.RequestedTheme = (ElementTheme)Preferences.Island.Theme;
        }
        else if (section == Pill)
        {
            card.CornerRadius = new CornerRadius(6);
            card.RequestedTheme = TaskbarPillWindow.IsLightTheme() ? ElementTheme.Light : ElementTheme.Dark;
        }
        if (compact) card.Padding = new Thickness(6, 2, 6, 2);
        grid.Children.Add(card);
        return grid;
    }

    private static string PreviewText(string section)
    {
        var s = Preferences;
        var island = s.Island;
        static string Battery(VigilWatt.Core.Models.DeviceStatus d)
            => d.BatteryPercent is int n ? $"{n}%" : "—";
        if (section == Pill)
        {
            var batteries = TaskbarPillWindow.SelectDevices(out var hidden).Select(Battery);
            if (hidden.Count > 0) batteries = batteries.Append($"+{hidden.Count}");
            var columns = batteries.Chunk(s.PillLayout == 1 ? 2 : 1)
                .Concat(MonitorService.PillColumns().Select(column => column[0].Heading is { } title
                    ? new[] { title, column[0].Text }
                    : column.Select(m => m.Text).ToArray())).ToArray();
            var items = columns.SelectMany(column => column).ToArray();
            if (items.Length == 0) return Strings.Current.Get("S_24962471b5");
            if (columns.Any(column => column.Length == 2))
                return string.Join("    ", columns.Select(column => column[0])) + "\n" +
                    string.Join("    ", columns.Select(column => column.ElementAtOrDefault(1) ?? ""));
            return string.Join(s.PillLayout == 2 ? " " : "   ·   ", items);
        }
        var devices = App.Services.Manager.Devices.Where(d => d.Source != VigilWatt.Core.Models.DeviceSource.System);
        if (section == Widgets)
        {
            var rows = devices.Where(d => d.IsOnline).Take(WidgetMaxDevicesOptions.Clamp(s.WidgetMaxDevices)).Select(d => DevicePresentation.Apply(d.Clone(), s).DisplayName + "  " + Battery(d));
            return string.Join("\n", rows.DefaultIfEmpty(Strings.Current.Get("S_fbaff846cc")));
        }
        var device = devices.FirstOrDefault(d => d.Id == island.Preferred) ?? devices.FirstOrDefault(d => d.IsOnline) ?? devices.FirstOrDefault();
        var parts = new List<string>();
        foreach (var key in island.Mini ? new[] { "device" } : island.Components)
        {
            if (key == "device") parts.Add(device == null ? Strings.Current.Get("S_fbaff846cc") : !device.IsOnline ? Strings.Current.Get("Tray_Offline") : Battery(device));
            else if (s.SystemMonitorEnabled) parts.Add(IslandWindow.MetricText(key));
        }
        return parts.Count == 0 ? Strings.Current.Get("S_d9238605bf") : string.Join("   ·   ", parts);
    }

    private Action Preview(string section)
    {
        var text = Caption("", 15);
        var scene = Scene(text, section);
        scene.MinHeight = 148;
        var sample = (Border)scene.Children.Last();
        _sample = sample;
        _sampleText = text;
        Surface.Children.Add(scene);
        return () =>
        {
            text.Text = PreviewText(section);
            if (section == Pill)
            {
                sample.RequestedTheme = TaskbarPillWindow.IsLightTheme() ? ElementTheme.Light : ElementTheme.Dark;
                if (Preferences.PillTextColor is 1 or 2 && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                    text.Foreground = new SolidColorBrush(Preferences.PillTextColor == 1 ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
                else text.ClearValue(TextBlock.ForegroundProperty);
            }
            if (section != Island) return;
            var options = Preferences.Island;
            sample.RequestedTheme = (ElementTheme)options.Theme;
            if (_pending != null) return;
            sample.Opacity = options.Opacity / 100d;
            text.FontSize = 15 * options.Scale / 100d;
        };
    }

    private void Row(string label, FrameworkElement control)
    {
        var row = new Grid { ColumnSpacing = 24, MinHeight = 64, Padding = new Thickness(20, 12, 20, 12) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        row.Children.Add(Caption(label));
        row.Children.Add(control);
        row.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 480;
            row.RowSpacing = narrow ? 8 : 0;
            row.ColumnSpacing = narrow ? 0 : 24;
            Grid.SetRow(control, narrow ? 1 : 0);
            Grid.SetColumn(control, narrow ? 0 : 1);
        };
        Surface.Children.Add(new Border { Style = (Style)Application.Current.Resources["AppCardStyle"],
            CornerRadius = new CornerRadius(12), Child = row });
    }

    private ToggleSwitch Switch(string label, bool value, Action<bool> save, bool master = false)
    {
        var toggle = new ToggleSwitch { IsOn = value, OnContent = Strings.Current.Get("S_b4217093bc"), OffContent = Strings.Current.Get("S_a3332f1c94"), MinWidth = 0 };
        if (master)
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, label);
            SwitchHost.Children.Add(toggle);
        }
        else Row(label, toggle);
        toggle.Toggled += (_, _) => save(toggle.IsOn);
        return toggle;
    }

    private ComboBox Choice(string label, int index, string[] labels, Action<int> save)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = Math.Max(0,index), MaxWidth = 260 };
        Row(label, combo);
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) save(combo.SelectedIndex); };
        return combo;
    }

    private void PositionGrid(IslandFixedPosition selected, bool enabled, Action<IslandFixedPosition> save)
    {
        string[] labels = [Strings.Current.Get("S_fef304a690"), Strings.Current.Get("S_db5ba671d2"), Strings.Current.Get("S_ddf11974a7"), Strings.Current.Get("S_e2e0c454e5"), Strings.Current.Get("S_4cc3885c18"), Strings.Current.Get("S_14ab1f2bce"), Strings.Current.Get("S_8537c17b8e"), Strings.Current.Get("S_13c12b064b"), Strings.Current.Get("S_eae5305a5c")];
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
        }
        for (int i = 0; i < labels.Length; i++)
        {
            var position = (IslandFixedPosition)i;
            var button = new RadioButton
            {
                Content = labels[i],
                GroupName = "IslandFixedPosition",
                IsChecked = position == selected,
                IsEnabled = enabled,
                MinWidth = 64,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, Strings.Current.Get("S_19d11d1b89") + labels[i]);
            button.Click += (_, _) => save(position);
            Grid.SetColumn(button, i % 3);
            Grid.SetRow(button, i / 3);
            grid.Children.Add(button);
        }
        Surface.Children.Add(Caption(Strings.Current.Get("S_7230466e39")));
        Surface.Children.Add(new Border
        {
            Style = (Style)Application.Current.Resources["AppCardStyle"],
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Child = grid
        });
    }

    private void SaveIsland(Func<IslandOptions, IslandOptions> change)
    {
        Notice.ActionButton = null;
        Notice.IsOpen = false;
        if (!Preferences.TrySaveIsland(change(Preferences.Island)))
        {
            _pending = null;
            NavigateTo(_section, SettingsScrollViewer.VerticalOffset);
            Error(Strings.Current.Get("S_0c72505be7") + AppSettings.LastSaveError);
            return;
        }
        ApplyIsland();
        _preview?.Invoke();
    }

    private void ApplyIsland()
    {
        var island = App.Services.Island;
        island.Apply();
        if (Preferences.Island.Enabled && !island.Hidden && !island.HasWindow)
        {
            Error(Strings.Current.Get("S_20684283b8"));
            Notice.ActionButton = ActionButton(Strings.Current.Get("S_b8784c8dd5"), () => { Notice.IsOpen = false; ApplyIsland(); });
        }
    }

    private void BuildIsland()
    {
        _draggingSlider = false;
        var old = Preferences.Island;
        Switch(Island, old.Enabled, v =>
        {
            Flush();
            SaveIsland(o => o with { Enabled = v });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        }, true);
        Observe(Preview(Island));
        if (!old.Enabled) Surface.Children.Add(Caption(Strings.Current.Get("S_9b24faba44"), 13));
        if (App.Services.Island.Hidden) Surface.Children.Add(Caption(Strings.Current.Get("S_853c75787f")));
        if (!Preferences.SystemMonitorEnabled) Surface.Children.Add(Link(Monitor, Strings.Current.Get("S_9bee22ed7b")));
        Surface.Children.Add(Caption(Strings.Current.Get("S_75589922ea")));
        var screens = new Dictionary<string,string> { [MonitorSelection.PrimaryToken] = Strings.Current.Get("S_cd1ffa09b6") };
        foreach (var monitor in MonitorCatalog.AllScreens()) screens[monitor.Id] = monitor.Label;
        string missing = string.IsNullOrWhiteSpace(old.ScreenLabel)
            ? Strings.Current.Get("S_10b888d63a")
            : old.ScreenLabel + Strings.Current.Get("S_84193375fd");
        screens.TryAdd(old.Screen, missing);
        var devices = new Dictionary<string,string> { [""] = Strings.Current.Get("S_17e2b24183") };
        foreach (var d in App.Services.Manager.Devices.Where(d => d.Source != VigilWatt.Core.Models.DeviceSource.System))
            devices[d.Id] = DevicePresentation.Apply(d.Clone(), Preferences).DisplayName;
        devices.TryAdd(old.Preferred, Strings.Current.Get("S_9f6160c137"));
        Choice(Strings.Current.Get("S_19821d947a"), old.Mini ? 1 : 0, [Strings.Current.Get("S_40fae00b7c"), Strings.Current.Get("S_2e67474d8d")], i =>
        {
            Flush();
            SaveIsland(o => o with { Mini = i == 1 });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        });
        Choice(Strings.Current.Get("S_9b44d3761b"), devices.Keys.ToList().IndexOf(old.Preferred), devices.Values.ToArray(),
            i => SaveIsland(o => o with { Preferred = devices.Keys.ElementAt(i) }));
        Surface.Children.Add(Caption(Strings.Current.Get("S_2e6cf09686")));
        Choice(Strings.Current.Get("S_0055f82266"), old.PositionMode == IslandPositionMode.Fixed ? 1 : 0,
            [Strings.Current.Get("S_316ef853c8"), Strings.Current.Get("S_7230466e39")], i =>
            {
                Flush();
                SaveIsland(o => o with
                {
                    PositionMode = i == 1 ? IslandPositionMode.Fixed : IslandPositionMode.Free
                });
                if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
            });
        PositionGrid(old.FixedPosition, old.PositionMode == IslandPositionMode.Fixed,
            position => SaveIsland(o => o with
            {
                PositionMode = IslandPositionMode.Fixed,
                FixedPosition = position
            }));
        Choice(Strings.Current.Get("S_1a13ea5910"), screens.Keys.ToList().IndexOf(old.Screen), screens.Values.ToArray(),
            i =>
            {
                string id = screens.Keys.ElementAt(i);
                SaveIsland(o => o with
                {
                    Screen = id,
                    ScreenLabel = id == MonitorSelection.PrimaryToken ? "" : screens[id]
                });
            });
        Switch(Strings.Current.Get("S_c6b57527e3"), old.LockPosition, v => SaveIsland(o => o with { LockPosition = v }));
        Switch(Strings.Current.Get("S_28c599a7ba"), old.RememberPosition, v => SaveIsland(o => o with { RememberPosition = v }));
        Switch(Strings.Current.Get("S_779146d314"), old.SnapEdges, v => SaveIsland(o => o with { SnapEdges = v }));
        Surface.Children.Add(ActionButton(Strings.Current.Get("S_db96771fdc"), () =>
        {
            _pending = null;
            SaveIsland(o => o with
            {
                PositionMode = IslandPositionMode.Free,
                FixedPosition = IslandFixedPosition.Top,
                Anchor = IslandSnapAnchor.Top,
                EdgeDocked = false,
                PositionX = 0,
                PositionY = o.EdgeGap,
                Screen = MonitorSelection.PrimaryToken,
                ScreenLabel = ""
            });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        }));
        Surface.Children.Add(Caption(Strings.Current.Get("S_09b58aa342")));
        Choice(Strings.Current.Get("S_788db1cfec"), old.Theme, [Strings.Current.Get("Language_Auto"),Strings.Current.Get("S_aa0819dfc4"),Strings.Current.Get("S_a6b75d0680")], i => SaveIsland(o => o with { Theme = i }));
        var opacity = new Slider { Width = 200, Minimum = 72, Maximum = 100, Value = old.Opacity };
        var scale = new Slider { Width = 200, Minimum = 85, Maximum = 125, StepFrequency = 5, Value = old.Scale };
        void Update()
        {
            opacity.Header = $"{opacity.Value:0}%";
            scale.Header = $"{scale.Value:0}%";
            if (_sample != null && _sampleText is TextBlock text)
            {
                _sample.Opacity = opacity.Value / 100;
                text.FontSize = 15 * scale.Value / 100;
            }
        }
        BindSliders(Update, () => SaveIsland(o => o with
        {
            Opacity = (int)opacity.Value, Scale = (int)scale.Value
        }), opacity, scale);
        Row(Strings.Current.Get("S_04405e4a9f"), opacity);
        Row(Strings.Current.Get("S_3a3ebd8ad6"), scale);
        Surface.Children.Add(ActionButton(Strings.Current.Get("S_1ffb176f0f"), () =>
        {
            _pending = null;
            SaveIsland(o => o with { Theme = 0, Opacity = 92, Scale = 100 });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        }));
        Switch(Strings.Current.Get("S_120efdc30a"), old.Hover, v => SaveIsland(o => o with { Hover = v }));
        Switch(Strings.Current.Get("S_5a481a1d63"), old.ReduceMotion, v => SaveIsland(o => o with { ReduceMotion = v }));
        Switch(Strings.Current.Get("S_c11997b971"), old.Quiet, v => SaveIsland(o => o with { Quiet = v }));
        if (old.Mini) Surface.Children.Add(Caption(Strings.Current.Get("S_3e5c05b6b2"), 13));
        if (!old.Mini)
        {
            var keys = IslandOptions.Keys.ToList();
            Order(keys.Select(k => k switch { "device" => Strings.Current.Get("S_949926cfe6"), "memory" => Strings.Current.Get("S_7d8f8c37ec"), "network" => Strings.Current.Get("S_de43684d1b"), _ => k.ToUpperInvariant() }).ToArray(),
                old.Components.Union(keys).Select(k => keys.IndexOf(k)).ToList(),
                i => Preferences.Island.Components.Contains(keys[i]),
                (order, selected) => SaveIsland(o => o with { Components = order.Where(selected.Contains).Select(i => keys[i]).ToArray() }));
        }
        Surface.Children.Add(Link(Alerts, Strings.Current.Get("S_97f5c0c80e")));
    }

    private void BindSliders(Action update, Action save, params Slider[] sliders)
    {
        void Schedule()
        {
            update();
            _pending = save;
            if (_delay == null)
            {
                _delay = DispatcherQueue.CreateTimer();
                _delay.IsRepeating = false;
                _delay.Interval = TimeSpan.FromMilliseconds(350);
                _delay.Tick += (_, _) => Flush();
            }
            _delay.Stop();
            if (!_draggingSlider) _delay.Start();
        }
        update();
        foreach (var slider in sliders)
        {
            slider.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
            {
                _draggingSlider = true;
                _delay?.Stop();
            }), true);
            void EndDrag(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
            {
                _draggingSlider = false;
                Flush();
            }
            slider.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), true);
            slider.AddHandler(UIElement.PointerCaptureLostEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(EndDrag), true);
            slider.ValueChanged += (_, _) => Schedule();
        }
    }

    private void BuildAlerts()
    {
        var old = Preferences.Island;
        Surface.Children.Add(Caption(Strings.Current.Get("S_53e9ea6b30")));
        var threshold = new Slider { Width = 200, Minimum = 0, Maximum = 80, StepFrequency = 1, Value = Preferences.LowBatteryThreshold };
        BindSliders(() => threshold.Header = threshold.Value == 0 ? Strings.Current.Get("S_6744b4c6a9") : $"{threshold.Value:0}%",
            () => Commit(s => s.LowBatteryThreshold = (int)threshold.Value), threshold);
        Row(Strings.Current.Get("S_d4c4b4ed5b"), threshold);
        Choice(Strings.Current.Get("S_c11f529644"), old.SystemBatteryAlert ? 1 : 0, [Strings.Current.Get("S_3a46d82fb6"), Strings.Current.Get("S_c286c42c98")],
            i => SaveIsland(o => o with { SystemBatteryAlert = i == 1 }));
        Surface.Children.Add(Caption(Strings.Current.Get("S_651f274470")));
        Choice(Strings.Current.Get("S_ac217e4d1c"), old.UpdateChannel, [Strings.Current.Get("S_3a46d82fb6"), Strings.Current.Get("S_c286c42c98"), Strings.Current.Get("S_f4709086a6")],
            i => SaveIsland(o => o with { UpdateChannel = i }));
        Surface.Children.Add(Caption(Strings.Current.Get("S_8c50f9e7f6")));
        int[] durations = [5, 8, 15];
        Choice(Strings.Current.Get("S_dba6be5408"), Array.IndexOf(durations, old.Seconds), [Strings.Current.Get("S_03510755ab"), Strings.Current.Get("S_6fc85930cc"), Strings.Current.Get("S_7b53eb921d")],
            i => SaveIsland(o => o with { Seconds = durations[i] }));
        Switch(Strings.Current.Get("S_c11997b971"), old.Quiet, v => SaveIsland(o => o with { Quiet = v }));
        Surface.Children.Add(Caption(Strings.Current.Get("S_7273a44a9d"), 13));
    }
}
