using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VigilWatt.App.Services;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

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
            return string.Join("  ", TaskbarPillWindow.SelectDevices(out _).Select(Battery)
                .Concat(MonitorService.PillColumns().SelectMany(c => c).Select(m => m.Text)).DefaultIfEmpty("暂无可显示的项目"));
        }
        var devices = App.Services.Manager.Devices.Where(d => d.Source != VigilWatt.Core.Models.DeviceSource.System);
        if (section == Widgets)
        {
            var rows = devices.Where(d => d.IsOnline).Take(WidgetMaxDevicesOptions.Clamp(s.WidgetMaxDevices)).Select(d => DevicePresentation.Apply(d.Clone(), s).DisplayName + "  " + Battery(d));
            return string.Join("\n", rows.DefaultIfEmpty("暂无在线设备"));
        }
        var online = devices.ToArray();
        var ids = island.CapsuleIds(online, 0, out int extra);
        var parts = new List<string>();
        foreach (var key in island.Mini ? new[] { "device" } : island.Components)
        {
            if (key == "device")
            {
                parts.AddRange(ids.Select(id => Battery(online.First(d => d.Id == id))).DefaultIfEmpty("暂无在线设备"));
                if (extra > 0) parts.Add($"+{extra}");
            }
            else if (s.SystemMonitorEnabled) parts.Add(IslandWindow.MetricText(key));
        }
        return parts.Count == 0 ? "请选择外设或开启系统监控" : string.Join("   ·   ", parts);
    }

    private Action PillPreview()
    {
        var fallback = Caption("", 13);
        var scene = Scene(fallback, Pill);
        var card = (Border)scene.Children.Last();
        var image = new Image { Stretch = Stretch.None };
        var scroll = new ScrollViewer { Content = image, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Surface.Children.Add(scene);
        return () =>
        {
            float scale = (float)(XamlRoot?.RasterizationScale ?? 1);
            var devices = TaskbarPillWindow.SelectDevices(out var hidden);
            var style = Preferences.PillStyle;
            using var bmp = TaskbarPillWindow.RenderSnapshot(devices, hidden, null, (int)Math.Round(40 * scale),
                scale, (int)Math.Round(style.MaxWidth * scale), 0, out int width, out var hits);
            card.RequestedTheme = TaskbarPillWindow.IsLightTheme() ? ElementTheme.Light : ElementTheme.Dark;
            if (width == 0)
            {
                fallback.Text = "当前宽度不足，请增大最大长度。";
                card.Child = fallback;
                return;
            }
            var source = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(width, bmp.Height);
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, width, bmp.Height),
                System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                var buffer = new byte[width * bmp.Height * 4];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
                using var stream = source.PixelBuffer.AsStream();
                stream.Write(buffer, 0, buffer.Length);
            }
            finally { bmp.UnlockBits(data); }
            source.Invalidate();
            image.Stretch = Stretch.Fill;
            image.Width = width / scale;
            image.Height = bmp.Height / scale;
            image.Source = source;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, string.Join("，", hits.Select(h => h.Tip)));
            card.Child = scroll;
        };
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
        var toggle = new ToggleSwitch { IsOn = value, OnContent = "开", OffContent = "关", MinWidth = 0 };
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
        string[] labels = ["左上", "上", "右上", "左", "居中", "右", "左下", "下", "右下"];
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
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "固定位置：" + labels[i]);
            button.Click += (_, _) => save(position);
            Grid.SetColumn(button, i % 3);
            Grid.SetRow(button, i / 3);
            grid.Children.Add(button);
        }
        Surface.Children.Add(Caption("固定位置"));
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
            Error("保存失败，已恢复上次设置。请重试。" + AppSettings.LastSaveError);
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
            Error("偏好已保存，灵动岛窗口未能启动。");
            Notice.ActionButton = ActionButton("重试", () => { Notice.IsOpen = false; ApplyIsland(); });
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
        if (!old.Enabled) Surface.Children.Add(Caption("已关闭。可继续调整预览，重新开启后沿用这些设置。", 13));
        if (App.Services.Island.Hidden) Surface.Children.Add(Caption("灵动岛已暂时隐藏，修改外观不会重新显示。"));
        if (!Preferences.SystemMonitorEnabled) Surface.Children.Add(Link(Monitor, "系统监控已关闭 · 管理采集"));
        Surface.Children.Add(Caption("显示方式"));
        var screens = new Dictionary<string,string> { [MonitorSelection.PrimaryToken] = "跟随主显示器" };
        foreach (var monitor in MonitorCatalog.AllScreens()) screens[monitor.Id] = monitor.Label;
        string missing = string.IsNullOrWhiteSpace(old.ScreenLabel)
            ? "原显示器（暂未连接）"
            : old.ScreenLabel + "（暂未连接）";
        screens.TryAdd(old.Screen, missing);
        var devices = new Dictionary<string,string> { [""] = "自动选择在线设备" };
        foreach (var d in App.Services.Manager.Devices.Where(d => d.Source != VigilWatt.Core.Models.DeviceSource.System))
            devices[d.Id] = DevicePresentation.Apply(d.Clone(), Preferences).DisplayName;
        devices.TryAdd(old.Preferred, "原设备（暂未连接）");
        Choice("默认形态", old.Mini ? 1 : 0, ["常规", "极简"], i =>
        {
            Flush();
            SaveIsland(o => o with { Mini = i == 1 });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        });
        Choice("首选设备", devices.Keys.ToList().IndexOf(old.Preferred), devices.Values.ToArray(),
            i => SaveIsland(o => o with { Preferred = devices.Keys.ElementAt(i) }));
        void Values(string label, double value, int[] values, string suffix, Action<int> save)
        {
            var list = values.Append((int)value).Distinct().Order().ToArray();
            Choice(label, Array.IndexOf(list, (int)value), list.Select(v => v + suffix).ToArray(), i => save(list[i]));
        }
        if (!old.Mini)
        {
            Choice("常驻设备", (int)old.DeviceMode, ["多设备", "首选设备", "最低电量", "定时轮换"],
                i => SaveIsland(o => o with { DeviceMode = (IslandDeviceMode)i }));
            Values("多设备上限", old.DeviceLimit, [1, 2, 3], " 台", v => SaveIsland(o => o with { DeviceLimit = v }));
            Values("轮换间隔", old.RotateSeconds, [5, 10, 15, 30, 60], " 秒", v => SaveIsland(o => o with { RotateSeconds = v }));
        }
        Surface.Children.Add(Caption("位置与行为"));
        Choice("定位模式", old.PositionMode == IslandPositionMode.Fixed ? 1 : 0,
            ["自由悬浮", "固定位置"], i =>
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
        Choice("显示器", screens.Keys.ToList().IndexOf(old.Screen), screens.Values.ToArray(),
            i =>
            {
                string id = screens.Keys.ElementAt(i);
                SaveIsland(o => o with
                {
                    Screen = id,
                    ScreenLabel = id == MonitorSelection.PrimaryToken ? "" : screens[id]
                });
            });
        Switch("位置锁定", old.LockPosition, v => SaveIsland(o => o with { LockPosition = v }));
        Switch("位置记忆", old.RememberPosition, v => SaveIsland(o => o with { RememberPosition = v }));
        Switch("边缘吸附", old.SnapEdges, v => SaveIsland(o => o with { SnapEdges = v }));
        Switch("允许跨屏拖动", old.CrossMonitor, v => SaveIsland(o => o with { CrossMonitor = v }));
        Values("吸附距离", old.SnapDistance, [0, 8, 16, 24, 32, 64], " DIP", v => SaveIsland(o => o with { SnapDistance = v }));
        Values("边缘间距", old.EdgeGap, [0, 4, 8, 12, 16, 24, 32], " DIP", v => SaveIsland(o => o with { EdgeGap = v }));
        Choice("展开方向", (int)old.ExpandDirection, ["自动", "向下", "向上", "向右", "向左"],
            i => SaveIsland(o => o with { ExpandDirection = (IslandExpandDirection)i }));
        Surface.Children.Add(Caption("贴边隐藏"));
        Switch("吸附后自动隐藏", old.AutoHide, v => SaveIsland(o => o with { AutoHide = v }));
        Choice("隐藏样式", (int)old.HideStyle, ["K2 把手", "极细窄条", "完全隐藏"],
            i => SaveIsland(o => o with { HideStyle = (IslandHideStyle)i }));
        Surface.Children.Add(Caption("自由悬浮并吸附后生效。完全隐藏时在原位置触边唤醒，也可从托盘打开。", 13));
        Values("触边唤醒", old.WakeMs, [50, 150, 250, 500], " ms", v => SaveIsland(o => o with { WakeMs = v }));
        Values("悬停展开延迟", old.HoverMs, [150, 330, 500, 800], " ms", v => SaveIsland(o => o with { HoverMs = v }));
        Values("离开收起", old.CollapseMs, [200, 400, 800, 1200], " ms", v => SaveIsland(o => o with { CollapseMs = v }));
        Values("收起后隐藏", old.HideMs, [500, 1000, 2000, 5000], " ms", v => SaveIsland(o => o with { HideMs = v }));
        Surface.Children.Add(ActionButton("恢复默认位置", () =>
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
        Surface.Children.Add(Caption("外观"));
        Choice("主题", old.Theme, ["跟随系统","浅色","深色"], i => SaveIsland(o => o with { Theme = i }));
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
        Row("不透明度", opacity);
        Row("界面缩放", scale);
        Surface.Children.Add(ActionButton("恢复默认外观", () =>
        {
            _pending = null;
            SaveIsland(o => o with { Theme = 0, Opacity = 92, Scale = 100 });
            if (!Notice.IsOpen) NavigateTo(Island, SettingsScrollViewer.VerticalOffset);
        }));
        Switch("悬停展开", old.Hover, v => SaveIsland(o => o with { Hover = v }));
        Switch("减少动画", old.ReduceMotion, v => SaveIsland(o => o with { ReduceMotion = v }));
        Switch("全屏免打扰", old.Quiet, v => SaveIsland(o => o with { Quiet = v }));
        if (old.Mini) Surface.Children.Add(Caption("极简仅显示首选设备。切换为常规后可编辑组件顺序。", 13));
        if (!old.Mini)
        {
            var keys = IslandOptions.Keys.ToList();
            Order(keys.Select(k => k switch { "device" => "外设", "memory" => "内存", "network" => "网速", _ => k.ToUpperInvariant() }).ToArray(),
                old.Components.Union(keys).Select(k => keys.IndexOf(k)).ToList(),
                i => Preferences.Island.Components.Contains(keys[i]),
                (order, selected) => SaveIsland(o => o with { Components = order.Where(selected.Contains).Select(i => keys[i]).ToArray() }));
        }
        Surface.Children.Add(Link(Alerts, "低电与更新提醒  ›"));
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
        Surface.Children.Add(Caption("外设电量"));
        var threshold = new Slider { Width = 200, Minimum = 0, Maximum = 80, StepFrequency = 1, Value = Preferences.LowBatteryThreshold };
        BindSliders(() => threshold.Header = threshold.Value == 0 ? "已关闭" : $"{threshold.Value:0}%",
            () => Commit(s => s.LowBatteryThreshold = (int)threshold.Value), threshold);
        Row("低电量提醒阈值 · 0 表示关闭", threshold);
        Choice("低电提醒", old.SystemBatteryAlert ? 1 : 0, ["优先灵动岛", "系统提醒"],
            i => SaveIsland(o => o with { SystemBatteryAlert = i == 1 }));
        Surface.Children.Add(Caption("软件更新"));
        Choice("发现新版本", old.UpdateChannel, ["优先灵动岛", "系统提醒", "仅手动查看"],
            i => SaveIsland(o => o with { UpdateChannel = i }));
        Surface.Children.Add(Caption("灵动岛提醒"));
        int[] durations = [5, 8, 15];
        Choice("紧凑提醒停留", Array.IndexOf(durations, old.Seconds), ["5 秒", "8 秒", "15 秒"],
            i => SaveIsland(o => o with { Seconds = durations[i] }));
        Switch("全屏免打扰", old.Quiet, v => SaveIsland(o => o with { Quiet = v }));
        Surface.Children.Add(Caption("灵动岛关闭、暂时隐藏或不可用时，按原通知规则回退。阈值不影响电量状态色。", 13));
    }
}
