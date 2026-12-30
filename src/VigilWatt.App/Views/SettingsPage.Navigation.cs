using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VigilWatt.App.Services;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 管理设置主页、子页返回栈与共享快照订阅。
/// 2026/12/30 11:10:00 agent
/// </summary>
public sealed partial class SettingsPage
{
    private const string Home = "设置", Island = "桌面灵动岛", Pill = "任务栏贴片", Monitor = "系统监控设置",
        Alerts = "通知与提醒", Devices = "设备与插件", Basic = "常规", Look = "外观", History = "历史与日志",
        Widgets = "桌面小组件", About = "关于";
    private string _section = Home;
    private readonly Stack<(string Section, double Offset, string Target)> _trail = new();
    private readonly Dictionary<string, Button> _links = new();
    private Action? _preview;
    private static AppSettings Preferences => App.Services.Settings;
    private static SystemTelemetryService MonitorService => App.Services.Telemetry;

    private int _refreshQueued;

    private void DeviceChanged(VigilWatt.Core.Models.DeviceStatus device) => QueuePreview();

    private void QueuePreview()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) != 0) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            if (IsLoaded) _preview?.Invoke();
        });
    }

    private void Observe(Action? refresh)
    {
        if (_preview != null)
        {
            MonitorService.Changed -= QueuePreview;
            App.Services.Manager.DeviceUpdated -= DeviceChanged;
            App.Services.Manager.DevicesChanged -= QueuePreview;
        }
        _preview = refresh;
        if (refresh == null) return;
        MonitorService.Changed += QueuePreview;
        App.Services.Manager.DeviceUpdated += DeviceChanged;
        App.Services.Manager.DevicesChanged += QueuePreview;
        refresh();
    }

    private void Error(string message)
    {
        Notice.Severity = InfoBarSeverity.Error;
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private bool Commit(Action<AppSettings> patch, Action? apply = null)
    {
        if (_sync) return false;
        Notice.ActionButton = null;
        Notice.IsOpen = false;
        if (!Preferences.TryPatch(patch))
        {
            Reload();
            NavigateTo(_section, SettingsScrollViewer.VerticalOffset);
            Error($"未保存，已还原。请重试。{AppSettings.LastSaveError}");
            return false;
        }
        try
        {
            apply?.Invoke();
            UpdateGroupSummaries();
            _preview?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("应用设置失败", ex);
            Error($"偏好已保存，应用失败，请重试。{ex.Message}");
            if (apply != null) Notice.ActionButton = ActionButton("重试", () =>
            {
                try { apply(); Notice.IsOpen = false; }
                catch (Exception retry) { Log.Error("重试失败", retry); Error(retry.Message); }
            });
        }
        return true;
    }

    private static TextBlock Caption(string text, double size = 15) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, CornerRadius = new CornerRadius(8) };
        button.Click += (_, _) => action();
        return button;
    }

    private Button Link(string section, string? label = null)
    {
        var link = ActionButton(label ?? section, () => Enter(section));
        _links[section] = link;
        return link;
    }

    private void Enter(string section)
    {
        if (section == About) { App.Services.MainWindow?.ShowAbout(); return; }
        if (section == _section) return;
        if (_trail.TryPeek(out var parent) && parent.Section == section)
        {
            _trail.Pop();
            NavigateTo(section, parent.Offset);
            return;
        }
        _trail.Push((_section, SettingsScrollViewer.VerticalOffset, section));
        NavigateTo(section);
        Back.Focus(FocusState.Programmatic);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (!_trail.TryPop(out var previous)) { NavigateTo(Home); return; }
        NavigateTo(previous.Section, previous.Offset);
        if (_links.TryGetValue(previous.Target, out var target)) target.Focus(FocusState.Keyboard);
        SettingsScrollViewer.ChangeView(null, previous.Offset, null, true);
    }

    internal void RevealMonitor() => Enter(Monitor);
    internal void RevealIsland() => Enter(Island);

    private void NavigateTo(string section, double offset = 0)
    {
        Flush();
        Observe(null);
        _draggingSlider = false;
        _sample = null;
        _sampleText = null;
        _section = Heading.Text = section;
        Notice.ActionButton = null;
        Notice.IsOpen = false;
        _links.Clear();
        Surface.Children.Clear();
        SwitchHost.Children.Clear();
        SearchHost.Visibility = section == Home ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = section == Home ? Visibility.Collapsed : Visibility.Visible;
        Back.Content = "‹ 返回";
        void Show(FrameworkElement item, string destination)
        {
            item.Visibility = destination == section ? Visibility.Visible : Visibility.Collapsed;
            if (item is Expander expander && destination == section) expander.IsExpanded = true;
        }
        Show(General, Basic);
        Show(Appearance, Look);
        Show(DataGroup, History);
        Show(LogExpander, History);
        Show(WidgetGroup, Widgets);
        Show(ProductImageGroup, Devices);
        Show(Plugins, Devices);
        Show(TaskbarGroup, Pill);
        switch (section)
        {
            case Home: Dashboard(); break;
            case Island: BuildIsland(); break;
            case Monitor: BuildMonitor(); break;
            case Alerts: BuildAlerts(); break;
            case Pill: BuildPill(); break;
            case Widgets: Observe(Preview(Widgets)); break;
        }
        SettingsContent.UpdateLayout();
        SettingsScrollViewer.ChangeView(null, offset, null, true);
    }

    private void SettingsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_section == Home && IsLoaded) Dashboard();
    }

    private static string State(bool enabled) => enabled ? "已开启" : "已关闭";

    private void Dashboard()
    {
        Surface.Children.Clear();
        _links.Clear();
        var s = Preferences;
        var query = SettingsSearchBox.Text.Trim();
        var cards = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        var found = 0;
        void Group(string name)
        {
            if (query.Length == 0) Surface.Children.Add(Caption(name));
        }
        void Entry(string name, string details, string keywords, string glyph, bool desktop = false)
        {
            if (!(name + details + keywords).Contains(query, StringComparison.OrdinalIgnoreCase)) return;
            found++;
            var button = Link(name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, "Settings." + name);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.MinHeight = 64;
            button.Padding = new Thickness(14, 10, 14, 10);
            button.CornerRadius = new CornerRadius(12);
            var body = new StackPanel { Spacing = 4 };
            var title = Caption(name, desktop ? 17 : 15);
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            body.Children.Add(title);
            var sub = Caption(details, 13);
            sub.Opacity = .78;
            body.Children.Add(sub);
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new FontIcon { Glyph = glyph, FontSize = 18 };
            var arrow = new FontIcon { Glyph = "\uE76C", FontSize = 12 };
            Grid.SetColumn(body, 1);
            Grid.SetColumn(arrow, 2);
            row.Children.Add(icon);
            row.Children.Add(body);
            row.Children.Add(arrow);
            if (desktop && query.Length == 0)
            {
                var stack = new StackPanel { Spacing = 12 };
                stack.Children.Add(Scene(Caption(PreviewText(name), 13), name));
                stack.Children.Add(row);
                button.Content = stack;
                cards.Children.Add(button);
            }
            else { button.Content = row; Surface.Children.Add(button); }
        }
        Group("桌面显示");
        if (query.Length == 0) Surface.Children.Add(cards);
        Entry(Island, State(s.Island.Enabled) + (s.Island.Mini ? " · 极简" : " · 常规"), "缩放 不透明度 主题 组件 首选设备 减少动画 悬停展开 显示器 全屏", "\uE7F4", true);
        Entry(Pill, State(s.PillRequested) + " · " + LayoutLabel(s.PillLayout), "外设电量 颜色 双行 锁定位置 显示器 排序 网速 下载 上传 CPU GPU 温度 内存 功耗 今日流量 重置 " + string.Join(" ", CollectTaskbarDeviceNames()), "\uE7F8", true);
        Entry(Widgets, State(s.WidgetEnabled) + " · " + SelectedLabel(WidgetModeCombo, "普通"), "最多显示设备 窗口层级 置顶", "\uE80F", true);
        void Layout()
        {
            var wide = cards.ActualWidth >= 720;
            cards.ColumnDefinitions.Clear();
            cards.RowDefinitions.Clear();
            for (int i = 0; i < 3; i++)
            {
                if (wide) cards.ColumnDefinitions.Add(new ColumnDefinition());
                else cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn((FrameworkElement)cards.Children[i], wide ? i : 0);
                Grid.SetRow((FrameworkElement)cards.Children[i], wide ? 0 : i);
            }
        }
        if (cards.Children.Count == 3)
        {
            Layout();
            cards.SizeChanged += (_, _) => { if ((cards.ActualWidth >= 720) != (cards.ColumnDefinitions.Count == 3)) Layout(); };
        }
        Group("监控与提醒");
        Entry(Monitor, $"{State(s.SystemMonitorEnabled)} · 采集、网卡、显卡与传感器", "网络 流量记录 NVIDIA CPU GPU 温度 功耗 清空", "\uE9D9");
        Entry(Alerts, $"低电阈值 {s.LowBatteryThreshold}% · 软件更新与提醒方式", "通知 全屏免打扰 停留时间 系统提醒", "\uE7ED");
        Entry(Devices, "品牌插件、设备与产品图片", "2.4G 联网 缓存 图片来源 " + string.Join(" ", OrderedPlugins().Select(p => p.DisplayName + " " + p.DisplayNameEn)), "\uE962");
        Group("应用");
        Entry(Basic, "启动与后台运行、剩余时间估算", "开机自动启动 最小化 托盘", "\uE713");
        Entry(Look, "窗口背景与显示效果", "云母 Mica Acrylic 亚克力", "\uE790");
        Entry(History, "数据采集、保留天数与日志", "历史 采样间隔 系统电池 仅匹配已注册设备 日志级别 清空日志 打开目录", "\uE81C");
        Entry(About, "版本与更新", "检查更新", "\uE946");
        if (found == 0) Surface.Children.Add(Caption("没有匹配的设置项"));
    }
}
