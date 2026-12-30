using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.SystemTelemetry;
using Microsoft.UI.Xaml.Media;
using static VigilWatt.App.Services.SystemTelemetryService;

namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 显示系统遥测及可独立启用的贴片项目。
/// 2026/12/26 21:06:00 Codex
/// </summary>
public sealed partial class SystemMonitorPage : Page
{
    private readonly ToggleSwitch _enabled = new() { Header = "系统监控" };
    private readonly ToggleSwitch _record = new() { Header = "记录流量（关闭窗口后继续）" };
    private readonly TextBlock _totals = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Grid _trend = new() { ColumnSpacing = 2, Height = 100 };
    private readonly TextBlock _axis = new() { Opacity = .8, TextWrapping = TextWrapping.Wrap };
    private TrafficLedger.Bar[] _bars = [];
    private readonly List<(Grid Cell, Border Up, Border Down, Border Missing)> _columns = [];
    private readonly TextBlock _days = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ToggleSwitch _advanced = new() { Header = "温度与功耗 · 本机 LibreHardwareMonitor (127.0.0.1:8085)" };
    private readonly CheckBox _nvidia = new() { Content = "同时查询 NVIDIA 驱动工具（System32 下的 nvidia-smi，每 5 秒）" };
    private readonly TextBlock _sensors = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _card = new() { Header = "任务栏 GPU 占用率", MinWidth = 250 };
    private readonly ComboBox _nic = new() { Header = "统计网卡", MinWidth = 250 };
    private readonly StackPanel _order = new() { Spacing = 4 };
    private readonly CheckBox[] _choices = new[] { "下载", "上传", "CPU", "内存", "GPU", "今日", "CPU 温度", "GPU 温度", "CPU 功耗", "GPU 功耗" }
        .Select(name => new CheckBox { Content = name, Margin = new Thickness(0, 0, 16, 0) }).ToArray();
    private readonly TextBlock _gpu = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
    private readonly TextBlock _status = new() { Opacity = .75 };
    private readonly TextBlock[] _values = Enumerable.Range(0, 4)
        .Select(_ => new TextBlock { Text = "—", FontSize = 22 }).ToArray();
    private static SystemTelemetryService MonitorService => App.Services.Telemetry;

    public SystemMonitorPage()
    {
        InitializeComponent();
        HeaderPanel.Children.Add(_enabled);
        HeaderPanel.Children.Add(_status);
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        for (int i = 0; i < 2; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        string[] captions = ["↓  下载速率", "↑  上传速率", "CPU 占用率", "物理内存占用率"];
        for (int i = 0; i < captions.Length; i++)
        {
            var card = new StackPanel { Padding = new Thickness(16), Spacing = 6,
                CornerRadius = new CornerRadius(8),
                Background = CardSurface.Background };
            card.Children.Add(new TextBlock { Text = captions[i], Opacity = .75 });
            card.Children.Add(_values[i]);
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            grid.Children.Add(card);
        }
        Overview.Children.Add(grid);
        Hardware.Children.Add(_gpu);
        HardwareOptions.Children.Add(_card);
        _card.DropDownOpened += (_, _) => PopulateCards((_card.SelectedItem as ComboBoxItem)?.Tag as string);
        HardwareOptions.Children.Add(_advanced);
        HardwareOptions.Children.Add(_nvidia);
        Hardware.Children.Add(_sensors);
        NetworkOptions.Children.Add(_nic);
        _nic.DropDownOpened += (_, _) => PopulateAdapters((_nic.SelectedItem as ComboBoxItem)?.Tag as string, true);
        NetworkOptions.Children.Add(_record);
        Traffic.Children.Add(_totals);
        var chart = new StackPanel { Spacing = 8 };
        chart.Children.Add(new TextBlock { Text = "近 30 天流量    ·    蓝色 ↓ 下载    绿色 ↑ 上传", TextWrapping = TextWrapping.Wrap });
        chart.Children.Add(_trend);
        chart.Children.Add(_axis);
        Traffic.Children.Add(chart);
        Traffic.Children.Add(new Expander { Header = "近 30 天 · 有记录的日期", Content = _days });

        var clear = new Button { Content = "清空流量记录" };
        clear.Click += Clear;
        NetworkOptions.Children.Add(clear);
        PillOptions.Children.Add(new Expander { Header = "任务栏项目与顺序", Content = _order, HorizontalAlignment = HorizontalAlignment.Stretch });
        var apply = new Button { Content = "应用设置" };
        apply.Click += Apply;
        ActionPanel.Children.Add(apply);

        Loaded += (_, _) =>
        {
            var s = App.Services.Settings;
            PopulateCards(s.PillGpuPath);
            PopulateAdapters(s.TrafficAdapter, false);
            foreach (StackPanel oldRow in _order.Children) oldRow.Children.Clear();
            _order.Children.Clear();
            foreach (var i in s.OrderedMetrics())
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Tag = i };
                var up = new Button { Content = "上移" };
                up.Click += (_, _) =>
                {
                    int n = _order.Children.IndexOf(row);
                    if (n <= 0) return;
                    _order.Children.RemoveAt(n);
                    _order.Children.Insert(n - 1, row);
                };
                _choices[i].Width = 160;
                row.Children.Add(_choices[i]);
                row.Children.Add(up);
                _order.Children.Add(row);
            }
            _record.IsOn = s.RecordTraffic;
            _advanced.IsOn = s.SensorsEnabled;
            _nvidia.IsChecked = s.NvidiaQuery;
            _enabled.IsOn = s.SystemMonitorEnabled;
            for (int i = 0; i < _choices.Length; i++) _choices[i].IsChecked = (s.MonitorItems & (1 << i)) != 0;
            MonitorService.Changed += Refresh;
            App.Services.MainWindow!.AppWindow.Changed += VisibilityChanged;
            MonitorService.ShowPage(App.Services.MainWindow!.AppWindow.IsVisible);
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            MonitorService.Changed -= Refresh;
            App.Services.MainWindow!.AppWindow.Changed -= VisibilityChanged;
            MonitorService.ShowPage(false);
        };
    }

    private void VisibilityChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
        => MonitorService.ShowPage(sender.IsVisible);

    private void Apply(object sender, RoutedEventArgs args)
    {
        var services = App.Services;
        var s = services.Settings;
        var old = (s.SystemMonitorEnabled, s.MonitorItems, s.RecordTraffic, s.SensorsEnabled, s.TrafficAdapter, s.PillOrder, s.PillGpuPath, s.NvidiaQuery);
        s.PillGpuPath = (_card.SelectedItem as ComboBoxItem)?.Tag as string;
        s.PillOrder = _order.Children.Cast<StackPanel>().Select(row => (int)row.Tag).ToArray();
        s.TrafficAdapter = (_nic.SelectedItem as ComboBoxItem)?.Tag as string;
        s.SensorsEnabled = _advanced.IsOn;
        s.NvidiaQuery = _nvidia.IsChecked == true;
        s.RecordTraffic = _record.IsOn;
        s.SystemMonitorEnabled = _enabled.IsOn;
        s.MonitorItems = 0;
        for (int i = 0; i < _choices.Length; i++)
            if (_choices[i].IsChecked == true) s.MonitorItems |= 1 << i;
        if (!s.Save())
        {
            (s.SystemMonitorEnabled, s.MonitorItems, s.RecordTraffic, s.SensorsEnabled, s.TrafficAdapter, s.PillOrder, s.PillGpuPath, s.NvidiaQuery) = old;
            _status.Text = "保存失败，仍使用此前的设置";
            return;
        }
        MonitorService.Apply();
        if (s.ShowTaskbarPill)
        {
            services.TaskbarBattery ??= new TaskbarPillManager();
            services.TaskbarBattery.RefreshFromSettings();
        }
        else
        {
            services.TaskbarBattery?.Dispose();
            services.TaskbarBattery = null;
        }
    }

    private void PopulateCards(string? selected)
    {
        _card.Items.Clear();
        _card.Items.Add(new ComboBoxItem { Content = "自动 · 最忙显卡" });
        int index = 0;
        foreach (var adapter in MonitorService.Adapters)
        {
            _card.Items.Add(new ComboBoxItem { Content = adapter.Name + " · " + adapter.Prefix.Split('_')[1], Tag = adapter.Path });
            if (string.Equals(selected, adapter.Path, StringComparison.OrdinalIgnoreCase)) index = _card.Items.Count - 1;
        }
        if (index == 0 && selected != null)
        {
            _card.Items.Add(new ComboBoxItem { Content = "已固定 · 等待设备匹配", Tag = selected });
            index = _card.Items.Count - 1;
        }
        _card.SelectedIndex = index;
    }

    private void PopulateAdapters(string? selected, bool enumerate)
    {
        _nic.Items.Clear();
        _nic.Items.Add(new ComboBoxItem { Content = "自动 · 在线物理以太网与 Wi-Fi" });
        int index = 0;
        if (enumerate)
        {
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    _nic.Items.Add(new ComboBoxItem { Content = nic.Name, Tag = nic.Id });
                    if (nic.Id == selected) index = _nic.Items.Count - 1;
                }
            }
            catch (System.Net.NetworkInformation.NetworkInformationException) { }
        }
        if (index == 0 && selected != null)
        {
            _nic.Items.Add(new ComboBoxItem { Content = selected, Tag = selected });
            index = _nic.Items.Count - 1;
        }
        _nic.SelectedIndex = index;
    }

    private async void Clear(object sender, RoutedEventArgs args)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "删除全部流量历史？",
            Content = "累计流量将重新开始，无法撤销。外设历史不受影响。",
            PrimaryButtonText = "删除", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        try { await MonitorService.ClearHistoryAsync(); }
        catch (Exception) { _status.Text = "清空失败，请检查流量库"; }
    }

    private void DrawTrend(TrafficLedger.Bar[] bars)
    {
        if (_bars.SequenceEqual(bars)) return;
        _bars = bars;
        var down = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);
        var up = new SolidColorBrush(Microsoft.UI.Colors.MediumSeaGreen);
        var empty = new SolidColorBrush(Microsoft.UI.Colors.Gray);
        var hit = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        static string Size(double bytes) => Rate(bytes).Replace("/s", "");
        double peak = bars.Max(b => b.Bytes is { } t ? (double)t.Rx + t.Tx : 0);
        _axis.Text = $"{bars[0].Day:MM-dd} → {bars[^1].Day:MM-dd}    ·    日峰值 {Size(peak)}    ·    灰线表示无记录";
        for (int i = 0; i < bars.Length; i++)
        {
            var bar = bars[i];
            if (i == _columns.Count)
            {
                _trend.ColumnDefinitions.Add(new ColumnDefinition());
                var column = new Grid { Background = hit };
                var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
                var upload = new Border { Background = up };
                var download = new Border { Background = down };
                var missing = new Border { Background = empty };
                stack.Children.Add(upload);
                stack.Children.Add(download);
                stack.Children.Add(missing);
                column.Children.Add(stack);
                Grid.SetColumn(column, i);
                _trend.Children.Add(column);
                _columns.Add((column, upload, download, missing));
            }
            var (cell, tx, rx, gap) = _columns[i];
            tx.Height = bar.Up * 100;
            rx.Height = bar.Down * 100;
            gap.Height = bar.Bytes.HasValue ? 0 : 2;
            string label = $"{bar.Day:yyyy-MM-dd}  ";
            if (bar.Bytes is { } total)
            {
                label += $"↓ {Size(total.Rx)}    ↑ {Size(total.Tx)}    合计 {Size((double)total.Rx + total.Tx)}";
            }
            else label += "无记录";
            ToolTipService.SetToolTip(cell, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cell, label);

        }
    }

    private void Refresh()
    {
        _sensors.Visibility = App.Services.Settings is { SystemMonitorEnabled: true, SensorsEnabled: true }
            ? Visibility.Visible : Visibility.Collapsed;
        _sensors.Text = string.Join("\n", MonitorService.Sensors.Select(x => $"{x.Label}    {x.Display}    ·    {x.Id}")
            .Prepend(MonitorService.SensorStatus));
        _gpu.Text = !App.Services.Settings.SystemMonitorEnabled ? "GPU   —" : MonitorService.Cards.Count == 0 ? "GPU   —   等待有效的引擎计数器" :
            string.Join("\n", MonitorService.Cards.Select(x => $"GPU   {Percent(x.Value)}    ·    {MonitorService.CardLabel(x.Key)}"));
        var today = DateOnly.FromDateTime(DateTime.Now);
        var days = MonitorService.History;
        static string Size(double n) => Rate(n).Replace("/s", "");
        static string Line(string name, TrafficLedger.Total? bytes) => bytes is { } t
            ? $"{name}    ↓ {Size(t.Rx)}    ↑ {Size(t.Tx)}    合计 {Size((double)t.Rx + t.Tx)}"
            : name + "    暂无记录";
        _totals.Text = string.Join("\n",
            Line("今日", days.TryGetValue(today, out var day) ? day : null),
            Line("本月", MonitorService.Months.TryGetValue((today.Year, today.Month), out var month) ? month : null),
            Line("累计", days.Count == 0 ? null : MonitorService.Lifetime),
            MonitorService.Coverage, MonitorService.Warning).TrimEnd();
        var bars = TrafficLedger.Trend(days, today);
        if (!_bars.SequenceEqual(bars))
        {
            DrawTrend(bars);
            _days.Text = string.Join("\n", Enumerable.Reverse(bars).Where(b => b.Bytes.HasValue)
                .Select(b => Line(b.Day.ToString("MM-dd"), b.Bytes)));
        }
        var sample = MonitorService.Latest;
        _values[0].Text = Rate(sample?.Download);
        _values[1].Text = Rate(sample?.Upload);
        _values[2].Text = Percent(sample?.CpuPercent);
        _values[3].Text = Percent(sample?.MemoryPercent);
        ToolTipService.SetToolTip(_values[3], sample?.TotalBytes is ulong total && sample.AvailableBytes is ulong free
            ? $"已用 {(total - free) / 1073741824d:0.0} / {total / 1073741824d:0.0} GiB" : "物理内存不可用");
        _status.Text = !App.Services.Settings.SystemMonitorEnabled ? "监控已关闭" :
            sample == null ? "等待读数" : $"更新于 {sample.At.ToLocalTime():HH:mm:ss}   ·   {sample.Transfers.Length} 个有效接口";
    }
}
