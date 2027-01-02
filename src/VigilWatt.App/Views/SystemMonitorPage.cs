using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.SystemTelemetry;
using Microsoft.UI.Xaml.Media;
using static VigilWatt.App.Services.SystemTelemetryService;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 只读展示共享系统快照和流量历史。
/// 2026/12/26 21:06:00 Codex
/// </summary>
public sealed partial class SystemMonitorPage : Page
{
    private readonly TextBlock _totals = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Grid _trend = new() { ColumnSpacing = 2, Height = 100 };
    private readonly TextBlock _axis = new() { Opacity = .8, TextWrapping = TextWrapping.Wrap };
    private TrafficLedger.Bar[] _bars = [];
    private readonly List<(Grid Cell, Border Up, Border Down, Border Missing)> _columns = [];
    private readonly TextBlock _days = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _sensors = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _gpu = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
    private readonly TextBlock _status = new() { Opacity = .75, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock[] _values = Enumerable.Range(0, 4)
        .Select(_ => new TextBlock { Text = "—", FontSize = 22 }).ToArray();
    private static SystemTelemetryService MonitorService => App.Services.Telemetry;

    public SystemMonitorPage()
    {
        InitializeComponent();
        DataContext = Strings.Current;
        HeaderPanel.Children.Add(_status);
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        for (int i = 0; i < 2; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        string[] captions = [Strings.Current.Get("S_c338630b36"), Strings.Current.Get("S_bc9ccf690e"), Strings.Current.Get("S_463689d3fa"), Strings.Current.Get("S_1b88698016")];
        for (int i = 0; i < captions.Length; i++)
        {
            var card = new StackPanel { Padding = new Thickness(16), Spacing = 6,
                CornerRadius = new CornerRadius(12),
                Background = CardSurface.Background };
            card.Children.Add(new TextBlock { Text = captions[i], Opacity = .75 });
            card.Children.Add(_values[i]);
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, i % 2);
            grid.Children.Add(card);
        }
        grid.SizeChanged += (_, e) =>
        {
            int count = e.NewSize.Width >= 780 ? 4 : e.NewSize.Width >= 390 ? 2 : 1;
            if (grid.ColumnDefinitions.Count == count) return;
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < count; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 4 / count; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < grid.Children.Count; i++)
            {
                Grid.SetRow((FrameworkElement)grid.Children[i], i / count);
                Grid.SetColumn((FrameworkElement)grid.Children[i], i % count);
            }
        };
        Overview.Children.Add(grid);
        Hardware.Children.Add(_gpu);
        Hardware.Children.Add(_sensors);
        Traffic.Children.Add(_totals);
        var chart = new StackPanel { Spacing = 8 };
        chart.Children.Add(new TextBlock { Text = Strings.Current.Get("S_302d0edc6e"), TextWrapping = TextWrapping.Wrap });
        chart.Children.Add(_trend);
        chart.Children.Add(_axis);
        Traffic.Children.Add(chart);
        Traffic.Children.Add(new Expander { Header = Strings.Current.Get("S_2be6387016"), Content = _days });

        Loaded += (_, _) =>
        {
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

    private void Configure_Click(object sender, RoutedEventArgs e)
        => App.Services.MainWindow?.ShowMonitorSettings();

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
        _axis.Text = Strings.Current.Format("S_e6b70e79ea", bars[0].Day, bars[^1].Day, Size(peak));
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
                label += Strings.Current.Format("S_545ae54135", Size(total.Rx), Size(total.Tx), Size((double)total.Rx + total.Tx));
            }
            else label += Strings.Current.Get("S_9c170e6344");
            ToolTipService.SetToolTip(cell, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cell, label);

        }
    }

    private void Refresh()
    {
        _sensors.Text = !App.Services.Settings.SensorsEnabled ? Strings.Current.Get("S_f7dfbdeea4") :
            string.IsNullOrEmpty(MonitorService.SensorStatus) ? Strings.Current.Get("S_b7f7ec2ed6") : string.Join("\n", MonitorService.Sensors.Select(x => $"{x.Label}    {x.Display}    ·    {x.Id}")
            .Prepend(MonitorService.SensorStatus));
        _gpu.Text = !App.Services.Settings.SystemMonitorEnabled ? "GPU   —" : MonitorService.Cards.Count == 0 ? Strings.Current.Get("S_bcd89d9742") :
            string.Join("\n", MonitorService.Cards.Select(x => $"GPU   {Percent(x.Value)}    ·    {MonitorService.CardLabel(x.Key)}"));
        var today = DateOnly.FromDateTime(DateTime.Now);
        var days = MonitorService.History;
        static string Size(double n) => Rate(n).Replace("/s", "");
        static string Line(string name, TrafficLedger.Total? bytes) => bytes is { } t
            ? Strings.Current.Format("S_e8548a686b", name, Size(t.Rx), Size(t.Tx), Size((double)t.Rx + t.Tx))
            : name + Strings.Current.Get("S_fa18418119");
        _totals.Text = string.Join("\n",
            Line(Strings.Current.Get("S_5c9cf5e0dd"), days.TryGetValue(today, out var day) ? day : null),
            Line(Strings.Current.Get("S_0eeecd26f2"), MonitorService.Months.TryGetValue((today.Year, today.Month), out var month) ? month : null),
            Line(Strings.Current.Get("S_23585a2033"), days.Count == 0 ? null : MonitorService.Lifetime),
            MonitorService.Coverage, MonitorService.Warning).TrimEnd();
        var bars = TrafficLedger.Trend(days, today);
        if (!_bars.SequenceEqual(bars))
        {
            DrawTrend(bars);
            _days.Text = string.Join("\n", Enumerable.Reverse(bars).Where(b => b.Bytes.HasValue)
                .Select(b => Line(b.Day.ToString("MM-dd"), b.Bytes)));
        }
        var settings = App.Services.Settings;
        Overview.Visibility = HardwareCard.Visibility = settings.SystemMonitorEnabled ? Visibility.Visible : Visibility.Collapsed;
        var sample = settings.SystemMonitorEnabled ? MonitorService.Latest : null;
        _values[0].Text = Rate(sample?.Download);
        _values[1].Text = Rate(sample?.Upload);
        _values[2].Text = Percent(sample?.CpuPercent);
        _values[3].Text = Percent(sample?.MemoryPercent);
        ToolTipService.SetToolTip(_values[3], sample?.TotalBytes is ulong total && sample.AvailableBytes is ulong free
            ? Strings.Current.Format("S_f873f53cad", (total - free) / 1073741824d, total / 1073741824d) : Strings.Current.Get("S_0be8c2f790"));
        _status.Text = !App.Services.Settings.SystemMonitorEnabled ? Strings.Current.Get("S_b5f6f6ec1e") :
            sample == null ? Strings.Current.Get("S_05c86f60e2") : Strings.Current.Format("S_1e9ca20639", settings.TrafficAdapter ?? Strings.Current.Get("S_c2d32a7f50"), sample.At.ToLocalTime(), sample.Transfers.Length);
    }
}
