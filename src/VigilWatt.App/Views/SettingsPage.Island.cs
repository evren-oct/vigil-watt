using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 编辑独立配置副本，保存成功后只重配灵动岛。
/// 2026/12/29 23:34:44 agent
/// </summary>
public sealed partial class SettingsPage
{
    internal void RevealIsland()
    {
        IslandGroup.IsExpanded = true;
        DispatcherQueue.TryEnqueue(() => IslandGroup.StartBringIntoView());
    }

    private async void Island_Click(object sender, RoutedEventArgs e)
    {
        try { await EditIslandAsync(); }
        catch (Exception ex) { Log.Warn($"灵动岛配置失败：{ex.Message}"); }
    }

    private async Task EditIslandAsync()
    {
        var settings = App.Services.Settings;
        var old = settings.Island;
        var panel = new StackPanel { Spacing = 12 };
        ToggleSwitch Toggle(string name, bool value)
        {
            var t = new ToggleSwitch { Header = name, IsOn = value, OnContent = "开启", OffContent = "关闭" };
            panel.Children.Add(t);
            return t;
        }
        ComboBox Choice(string name, int index, params string[] labels)
        {
            var box = new ComboBox { Header = name, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var label in labels) box.Items.Add(label);
            box.SelectedIndex = Math.Max(0, index);
            panel.Children.Add(box);
            return box;
        }
        Slider Range(string name, int min, int max, int step, int value)
        {
            var slider = new Slider { Minimum = min, Maximum = max, StepFrequency = step, Value = value, Header = $"{name} {value}%" };
            slider.ValueChanged += (_, e) => slider.Header = $"{name} {e.NewValue:0}%";
            panel.Children.Add(slider);
            return slider;
        }
        var enable = Toggle("启用桌面灵动岛", old.Enabled);
        var mode = Choice("默认形态", old.Mini ? 1 : 0, "常规", "极简");
        var screens = new Dictionary<string,string> { [MonitorSelection.PrimaryToken] = "跟随主显示器" };
        foreach (var monitor in MonitorCatalog.AllScreens()) screens[monitor.Id] = monitor.Label;
        screens.TryAdd(old.Screen, "原显示器（暂未连接）");
        var screen = Choice("显示器", screens.Keys.ToList().IndexOf(old.Screen), screens.Values.ToArray());
        var devices = new Dictionary<string,string> { [""] = "自动选择在线设备" };
        foreach (var d in App.Services.Manager.Devices.Where(d => d.Source != VigilWatt.Core.Models.DeviceSource.System)) devices[d.Id] = DevicePresentation.Apply(d, settings).DisplayName;
        devices.TryAdd(old.Preferred, "原设备（暂未连接）");
        var preferred = Choice("首选设备", devices.Keys.ToList().IndexOf(old.Preferred), devices.Values.ToArray());
        var theme = Choice("主题", old.Theme, "跟随系统", "浅色", "深色");
        var opacity = Range("不透明度", 72, 100, 1, old.Opacity);
        var zoom = Range("缩放", 85, 125, 5, old.Scale);
        var hover = Toggle("悬停展开", old.Hover);
        var quiet = Toggle("全屏免打扰", old.Quiet);
        var motion = Toggle("减少动画", old.ReduceMotion);
        var battery = Choice("低电提醒", old.SystemBatteryAlert ? 1 : 0, "优先灵动岛", "系统提醒");
        var update = Choice("发现新版本", old.UpdateChannel, "优先灵动岛", "系统提醒", "仅手动查看");
        int[] durations = [5, 8, 15];
        var duration = Choice("紧凑提醒停留", Array.IndexOf(durations, old.Seconds), "5 秒", "8 秒", "15 秒");
        panel.Children.Add(new TextBlock { Text = "常规组件 · 按顺序显示", FontSize = 15 });
        var order = old.Components.Union(IslandOptions.Keys).ToList();
        var enabled = old.Components.ToHashSet();
        var rows = new StackPanel { Spacing = 4 };
        panel.Children.Add(rows);
        void Build()
        {
            rows.Children.Clear();
            foreach (var key in order)
            {
                var label = key switch { "device" => "外设", "memory" => "内存", "network" => "网速", _ => key.ToUpperInvariant() };
                var check = new CheckBox { Content = label, IsChecked = enabled.Contains(key), Width = 144 };
                check.Click += (_, _) => { if (check.IsChecked == true) enabled.Add(key); else enabled.Remove(key); };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { check } };
                foreach (int offset in new[] { -1, 1 })
                {
                    int to = order.IndexOf(key) + offset;
                    var move = new Button { Content = offset < 0 ? "上移" : "下移", IsEnabled = to >= 0 && to < order.Count };
                    move.Click += (_, _) => { order.Remove(key); order.Insert(to,key); Build(); };
                    row.Children.Add(move);
                }
                rows.Children.Add(row);
            }
        }
        Build();
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "桌面灵动岛", PrimaryButtonText = "保存并应用", CloseButtonText = "取消",
            Content = new ScrollViewer { MaxHeight = 480, Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var options = (old with
        {
            Enabled = enable.IsOn, Mini = mode.SelectedIndex == 1,
            Screen = screens.Keys.ElementAt(screen.SelectedIndex), Preferred = devices.Keys.ElementAt(preferred.SelectedIndex),
            Theme = theme.SelectedIndex, Opacity = (int)opacity.Value, Scale = (int)zoom.Value,
            Hover = hover.IsOn, Quiet = quiet.IsOn, ReduceMotion = motion.IsOn,
            SystemBatteryAlert = battery.SelectedIndex == 1, UpdateChannel = update.SelectedIndex,
            Seconds = durations[duration.SelectedIndex], Components = order.Where(enabled.Contains).ToArray()
        }).Normalize();
        if (!TrySaveSettings(options)) return;
        App.Services.Island.Apply();
    }
}
