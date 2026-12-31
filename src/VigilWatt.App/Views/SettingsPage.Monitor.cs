using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.Utils;
using VigilWatt.Core.Settings;
using Windows.ApplicationModel.DataTransfer;

namespace VigilWatt.App.Views;

/// <summary>
/// 功 能： 配置唯一采集源和独立的任务栏显示项目。
/// 2026/12/30 11:16:00 agent
/// </summary>
public sealed partial class SettingsPage
{
    private void ApplyPill()
    {
        var services = App.Services;
        if (!Preferences.ShowTaskbarPill)
        {
            services.TaskbarBattery?.Dispose();
            services.TaskbarBattery = null;
        }
        else if (services.TaskbarBattery == null) services.TaskbarBattery = new TaskbarPillManager();
        else services.TaskbarBattery.RefreshFromSettings();
        if (Preferences.ShowTaskbarPill && services.TaskbarBattery?.Attached != true)
        {
            Error("偏好已保存，贴片尚未连接任务栏。");
            Notice.ActionButton = ActionButton("重试", () => { Notice.IsOpen = false; ApplyPill(); });
        }
    }

    private void ApplyMonitor()
    {
        MonitorService.Apply();
        ApplyPill();
    }

    private void BuildMonitor()
    {
        var settings = Preferences;
        void Configure()
        {
            ApplyMonitor();
            NavigateTo(Monitor, SettingsScrollViewer.VerticalOffset);
        }
        Switch(Monitor, settings.SystemMonitorEnabled, v => Commit(s => s.SystemMonitorEnabled = v, Configure), true);
        Surface.Children.Add(Caption(settings.SystemMonitorEnabled ? "各显示区域共享同一次采集。" : "监控已关闭。保留流量历史、网卡和显示选择。"));
        Surface.Children.Add(ActionButton("查看系统监控  ›", () => App.Services.MainWindow?.SelectMenu("system")));
        ComboBox Selector(Action<ComboBox, bool> populate, Action<string?> save)
        {
            var combo = new ComboBox { MaxWidth = 260 };
            bool populating = false;
            populate(combo, false);
            combo.DropDownOpened += (_, _) =>
            {
                populating = true;
                try { populate(combo, true); }
                finally { populating = false; }
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (!populating && combo.SelectedItem is ComboBoxItem item)
                    save(item.Tag as string);
            };
            return combo;
        }
        var nic = Selector((box, enumerate) => PopulateAdapters(box, settings.TrafficAdapter, enumerate),
            id => Commit(s => s.TrafficAdapter = id, ApplyMonitor));
        var card = Selector((box, _) => PopulateCards(box, settings.PillGpuPath),
            path => Commit(s => s.PillGpuPath = path, ApplyMonitor));
        nic.IsEnabled = card.IsEnabled = settings.SystemMonitorEnabled;
        Surface.Children.Add(Caption("网络与流量"));
        Row("统计网卡", nic);
        Switch("记录网络流量", settings.RecordTraffic, v => Commit(s => s.RecordTraffic = v, ApplyMonitor)).IsEnabled = settings.SystemMonitorEnabled;
        Surface.Children.Add(Caption("显卡与传感器"));
        Row("显示的 GPU", card);
        Switch("本机 LibreHardwareMonitor · 127.0.0.1:8085", settings.SensorsEnabled,
            v => Commit(s => s.SensorsEnabled = v, Configure)).IsEnabled = settings.SystemMonitorEnabled;
        Switch("NVIDIA 独立查询", settings.NvidiaQuery,
            v => Commit(s => s.NvidiaQuery = v, ApplyMonitor)).IsEnabled = settings.SystemMonitorEnabled && settings.SensorsEnabled;
        Surface.Children.Add(Caption("请仅允许本机访问。每 5 秒运行 System32 下的 nvidia-smi 可能唤醒独立显卡，增加功耗。", 13));
        var status = Caption("", 13);
        Surface.Children.Add(status);
        Observe(() => status.Text = !settings.SensorsEnabled ? "传感器未启用" :
            !settings.SystemMonitorEnabled ? "监控已关闭" : string.IsNullOrEmpty(MonitorService.SensorStatus) ? "暂无传感器样本" : MonitorService.SensorStatus);
        Surface.Children.Add(Caption("显示位置"));
        Surface.Children.Add(Link(Pill));
        Surface.Children.Add(Link(Island));
        var clear = new Button { Content = "清空流量记录" };
        clear.Click += Clear;
        Surface.Children.Add(clear);
    }

    private static string LayoutLabel(int layout) => layout switch { 1 => "双行", 2 => "紧凑", 3 => "混合", _ => "单行" };

    private void BuildPill()
    {
        var settings = Preferences;
        Switch(Pill, settings.PillRequested, v => Commit(s => s.PillEnabled = v,
            settings.SystemMonitorEnabled && settings.MonitorItems != 0 ? ApplyMonitor : ApplyPill), true);
        var refresh = PillPreview();
        var hint = Caption("", 13);
        Surface.Children.Add(hint);
        Observe(() =>
        {
            refresh();
            hint.Text = !settings.PillRequested ? "贴片已关闭，可预设显示内容。" :
                !settings.ShowTaskbarPill ? "没有有效项目。请勾选外设电量，或启用所选指标的采集。" :
                settings.MonitorItems != settings.ActiveMetrics ? "部分指标需要开启系统监控、流量记录或传感器。" : "宽度不足时按顺序显示，悬停查看其余指标。";
        });
        Surface.Children.Add(Link(Monitor, settings.SystemMonitorEnabled ? "监控设置  ›" : "需开启系统监控才能显示系统指标  ›"));
        Surface.Children.Add(Caption("布局与颜色"));
        var style = settings.PillStyle;
        void StyleChange(Func<PillOptions, PillOptions> change)
        {
            Commit(s => s.PillStyle = change(s.PillStyle).Normalize(), ApplyPill);
        }
        Switch("高级排版", style.Advanced, v =>
        {
            StyleChange(o => o with { Advanced = v });
            if (!Notice.IsOpen) NavigateTo(Pill, SettingsScrollViewer.VerticalOffset);
        });
        if (!style.Advanced)
            Choice("布局", Math.Clamp(settings.PillLayout, 0, 3), ["单行","双行","紧凑","混合"],
                i => Commit(s => s.PillLayout = i, ApplyPill));
        Surface.Children.Add(Caption("混合布局按类型配对系统指标。高度不足时自动退回单行，空位不足时缩短单位或折叠。", 13));
        if (style.Advanced)
        {
            void Size(string label, int value, int[] choices, Action<int> save)
            {
                int[] list = choices.Append(value).Distinct().Order().ToArray();
                Choice(label, Array.IndexOf(list, value), list.Select(n => n == 0 ? "隐藏" : n + " DIP").ToArray(),
                    i => save(list[i]));
            }
            Choice("文字对齐", style.Alignment, ["左对齐", "居中", "右对齐"], i => StyleChange(o => o with { Alignment = i }));
            Choice("字体", style.Font, PillOptions.Fonts, i => StyleChange(o => o with { Font = i }));
            Switch("粗体", style.Bold, v => StyleChange(o => o with { Bold = v }));
            Size("字号", style.Size, Enumerable.Range(10, 11).ToArray(), v => StyleChange(o => o with { Size = v }));
            Size("图标", style.IconSize, [0, 12, 14, 16, 18, 20, 24], v => StyleChange(o => o with { IconSize = v }));
            Size("列间距", style.Gap, [1, 3, 5, 8, 12, 16], v => StyleChange(o => o with { Gap = v }));
            Size("最大长度", style.MaxWidth, [80, 120, 160, 240, 320, 480, 640, 960], v => StyleChange(o => o with { MaxWidth = v }));
            Choice("网速单位", style.Unit, ["字节每秒 · B/s", "比特每秒 · b/s", "简写 · K / M / G"],
                i => StyleChange(o => o with { Unit = i }));
            Switch("指标简称", style.ShortLabels, v => StyleChange(o => o with { ShortLabels = v }));
        }
        var warning = new Button { Content = "文字对比度低 · 改为自动" };
        void Contrast()
        {
            warning.Visibility = (settings.PillTextColor == (TaskbarPillWindow.IsLightTheme() ? 1 : 2))
                ? Visibility.Visible : Visibility.Collapsed;
        }
        var color = Choice("文字颜色", Math.Clamp(settings.PillTextColor, 0, 2), ["自动跟随任务栏","浅色文字","深色文字"], i =>
        {
            Commit(s => s.PillTextColor = i, ApplyPill);
            Contrast();
        });
        warning.Click += (_, _) => color.SelectedIndex = 0;
        Contrast();
        Surface.Children.Add(warning);
        string[] names = ["下载", "上传", "CPU", "内存", "GPU", "今日流量", "CPU 温度", "GPU 温度", "CPU 功耗", "GPU 功耗"];
        Order(names,
            settings.OrderedMetrics().ToList(), i => (settings.MonitorItems & (1 << i)) != 0,
            (order, selected) =>
            {
                var mask = selected.Aggregate(settings.MonitorItems & ~1023, (bits, i) => bits | (1 << i));
                var changed = settings.SystemMonitorEnabled && settings.PillRequested && mask != settings.MonitorItems;
                Commit(s => { s.PillOrder = order.ToArray(); s.MonitorItems = mask; }, changed ? ApplyMonitor : ApplyPill);
            }, style.Advanced ? "启用系统指标" : "显示项目与顺序", !style.Advanced);
        if (style.Advanced)
        {
            int count = TaskbarBatteryOptions.Choices.Max();
            var labels = names.Concat(Enumerable.Range(1, count).Select(i => $"设备 {i}")).ToArray();
            Surface.Children.Add(Caption("列与上下位置"));
            Surface.Children.Add(Caption("拖动或用按钮调整顺序。勾选表示放在前一个可见项目下方，每列最多两项。设备编号按电量优先级分配，未启用的项目自动跳过。", 13));
            Order(labels, style.Order(Enumerable.Range(10, count).Concat(settings.OrderedMetrics())).ToList(),
                i => style.Lower.Contains(i), (order, selected) =>
                    StyleChange(o => o with { Columns = order.ToArray(), Lower = selected.ToArray() }),
                "与前项同列");
        }
    }

    private void Order(string[] labels, List<int> order, Func<int, bool> enabled, Action<List<int>, HashSet<int>> save,
        string heading = "显示项目与顺序", bool movable = true)
    {
        Surface.Children.Add(Caption(heading));
        var rows = new StackPanel { Spacing = 2 };
        Surface.Children.Add(rows);
        var selected = order.Where(enabled).ToHashSet();
        int? dragging = null;
        void Move(int key, int target)
        {
            if (target < 0 || target >= order.Count || order.IndexOf(key) == target) return;
            order.Remove(key);
            order.Insert(target, key);
            save(order, selected);
            DrawRows(key);
        }
        void DrawRows(int focus)
        {
            rows.Children.Clear();
            foreach (int key in order)
            {
                var row = new Grid { MinHeight = 48, ColumnSpacing = 8, Padding = new Thickness(12, 0, 12, 0), AllowDrop = true };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var check = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Content = labels[key], IsChecked = selected.Contains(key), CanDrag = movable };
                check.Click += (_, _) =>
                {
                    if (check.IsChecked == true) selected.Add(key);
                    else selected.Remove(key);
                    save(order, selected);
                };
                check.DragStarting += (_, e) =>
                {
                    dragging = key;
                    e.Data.RequestedOperation = DataPackageOperation.Move;
                    e.Data.SetText(labels[key]);
                };
                check.DropCompleted += (_, _) => dragging = null;
                row.DragOver += (_, e) => { if (dragging.HasValue) e.AcceptedOperation = DataPackageOperation.Move; };
                row.Drop += (_, _) => { if (dragging is int source) Move(source, order.IndexOf(key)); };
                row.Children.Add(check);
                foreach (int delta in movable ? new[] { -1, 1 } : Array.Empty<int>())
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    int target = order.IndexOf(key) + delta;
                    var button = ActionButton(delta < 0 ? "上移" : "下移", () => Move(key, target));
                    button.VerticalAlignment = VerticalAlignment.Center;
                    button.IsEnabled = target >= 0 && target < order.Count;
                    Grid.SetColumn(button, row.ColumnDefinitions.Count - 1);
                    row.Children.Add(button);
                }
                rows.Children.Add(new Border { Style = (Style)Application.Current.Resources["AppCardStyle"], Child = row });
                if (focus == key) check.Focus(FocusState.Keyboard);
            }
        }
        DrawRows(-1);
    }

    private void PopulateCards(ComboBox card, string? selected)
    {
        card.Items.Clear();
        card.Items.Add(new ComboBoxItem { Content = "自动 · 最忙显卡" });
        int index = 0;
        foreach (var adapter in MonitorService.Adapters)
        {
            card.Items.Add(new ComboBoxItem { Content = adapter.Name + " · " + adapter.Prefix.Split('_')[1], Tag = adapter.Path });
            if (string.Equals(selected, adapter.Path, StringComparison.OrdinalIgnoreCase)) index = card.Items.Count - 1;
        }
        if (index == 0 && selected != null)
        {
            card.Items.Add(new ComboBoxItem { Content = "已固定 · 等待设备匹配", Tag = selected });
            index = card.Items.Count - 1;
        }
        card.SelectedIndex = index;
    }

    private void PopulateAdapters(ComboBox network, string? selected, bool enumerate)
    {
        network.Items.Clear();
        network.Items.Add(new ComboBoxItem { Content = "自动 · 在线物理以太网与 Wi-Fi" });
        int index = 0;
        if (enumerate)
        {
            try
            {
                foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    network.Items.Add(new ComboBoxItem { Content = nic.Name, Tag = nic.Id });
                    if (nic.Id == selected) index = network.Items.Count - 1;
                }
            }
            catch (System.Net.NetworkInformation.NetworkInformationException ex) { Log.Warn(ex.Message); }
        }
        if (index == 0 && selected != null)
        {
            network.Items.Add(new ComboBoxItem { Content = selected, Tag = selected });
            index = network.Items.Count - 1;
        }
        network.SelectedIndex = index;
    }

    private async void Clear(object sender, RoutedEventArgs args)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "删除全部流量历史？",
            Content = "累计流量将重新开始，无法撤销。外设历史不受影响。",
            PrimaryButtonText = "删除", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await MonitorService.ClearHistoryAsync();
            ShowSavedFeedback("流量记录已清空");
        }
        catch (Exception ex) { Log.Warn(ex.Message); Error("清空失败，请检查流量库"); }
    }

}
