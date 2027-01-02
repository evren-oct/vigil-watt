using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using VigilWatt.App.Localization;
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
            Error(Strings.Current.Format("S_f6c98de3cd", AppSettings.LastSaveError));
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
            Error(Strings.Current.Format("S_343184b1d1", ex.Message));
            if (apply != null) Notice.ActionButton = ActionButton(Strings.Current.Get("S_b8784c8dd5"), () =>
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
        _section = section;
        Heading.Text = SectionTitle(section);
        Notice.ActionButton = null;
        Notice.IsOpen = false;
        _links.Clear();
        Surface.Children.Clear();
        SwitchHost.Children.Clear();
        SearchHost.Visibility = section == Home ? Visibility.Visible : Visibility.Collapsed;
        Back.Visibility = section == Home ? Visibility.Collapsed : Visibility.Visible;
        Back.Content = Strings.Current.Get("S_34fc7eb1d6");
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

    private static string State(bool enabled) => enabled ? Strings.Current.Get("S_8a4ef3e48e") : Strings.Current.Get("S_6744b4c6a9");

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
            var titleText = SectionTitle(name);
            if (!(titleText + name + details + keywords).Contains(query, StringComparison.OrdinalIgnoreCase)) return;
            found++;
            var button = Link(name, titleText);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, "Settings." + name);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.MinHeight = 64;
            button.Padding = new Thickness(14, 10, 14, 10);
            button.CornerRadius = new CornerRadius(12);
            var body = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            var title = Caption(titleText, desktop ? 17 : 15);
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
                button.Padding = new Thickness(6, 8, 6, 8);
                row.ColumnSpacing = 4;
                row.ColumnDefinitions[0].Width = row.ColumnDefinitions[2].Width = new GridLength(20);
                icon.HorizontalAlignment = arrow.HorizontalAlignment = HorizontalAlignment.Center;
                title.TextAlignment = sub.TextAlignment = TextAlignment.Center;
                var stack = new StackPanel { Spacing = 8 };
                stack.Children.Add(Scene(Caption(PreviewText(name), 12), name, compact: true));
                stack.Children.Add(row);
                button.Content = stack;
                cards.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(button, cards.Children.Count);
                cards.Children.Add(button);
            }
            else { button.Content = row; Surface.Children.Add(button); }
        }
        Group(Strings.Current.Get("S_2120283c81"));
        if (query.Length == 0) Surface.Children.Add(cards);
        Entry(Island, State(s.Island.Enabled) + (s.Island.Mini ? Strings.Current.Get("S_9177921aff") : Strings.Current.Get("S_3d4967811b")), Strings.Current.Get("S_57b6552502"), "\uE7F4", true);
        Entry(Pill, State(s.PillRequested) + " · " + LayoutLabel(s.PillLayout), Strings.Current.Get("S_64fd430c9d") + string.Join(" ", CollectTaskbarDeviceNames()), "\uE7F8", true);
        Entry(Widgets, State(s.WidgetEnabled) + " · " + SelectedLabel(WidgetModeCombo, Strings.Current.Get("S_de907d10df")), Strings.Current.Get("S_28a4d8f2b0"), "\uE80F", true);
        Group(Strings.Current.Get("S_5256c8a94a"));
        Entry(Monitor, Strings.Current.Format("S_79a7087d7e", State(s.SystemMonitorEnabled)), Strings.Current.Get("S_f51ab76db8"), "\uE9D9");
        Entry(Alerts, Strings.Current.Format("S_197dd1427a", s.LowBatteryThreshold), Strings.Current.Get("S_d18925430d"), "\uE7ED");
        Entry(Devices, Strings.Current.Get("S_b779520081"), Strings.Current.Get("S_1021997490") + string.Join(" ", OrderedPlugins().Select(p => p.DisplayName + " " + p.DisplayNameEn)), "\uE962");
        Group(Strings.Current.Get("S_63c73c4730"));
        Entry(Basic, Strings.Current.Get("S_9ca469b075"), Strings.Current.Get("S_8a34bc9381"), "\uE713");
        Entry(Look, Strings.Current.Get("S_95237a6df5"), Strings.Current.Get("S_3914339139"), "\uE790");
        Entry(History, Strings.Current.Get("S_2ae2aa9045"), Strings.Current.Get("S_56c6963175"), "\uE81C");
        Entry(About, Strings.Current.Get("S_cebbc1f61c"), Strings.Current.Get("S_a6df38586d"), "\uE946");
        if (found == 0) Surface.Children.Add(Caption(Strings.Current.Get("S_fafc98f909")));
    }

    private static string SectionTitle(string section) => section switch
    {
        Home => Strings.Current.Get("Settings_Title"),
        Island => Strings.Current.Get("S_dc27d875f5"),
        Pill => Strings.Current.Get("S_d6319bd3a9"),
        Monitor => Strings.Current.Get("S_b89a9d7632"),
        Alerts => Strings.Current.Get("S_f92be4912e"),
        Devices => Strings.Current.Get("S_2e70804f4d"),
        Basic => Strings.Current.Get("S_59ec3e229b"),
        Look => Strings.Current.Get("S_09b58aa342"),
        History => Strings.Current.Get("S_1ed8f347e8"),
        Widgets => Strings.Current.Get("S_1f3f1d8033"),
        About => Strings.Current.Get("S_bed172efc9"),
        _ => section,
    };
}
