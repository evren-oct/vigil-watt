using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using VigilWatt.App.Services;
using VigilWatt.Core.Utils;
using Windows.ApplicationModel.DataTransfer;

using VigilWatt.App.Localization;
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
            Error(Strings.Current.Get("S_43081c8e5b"));
            Notice.ActionButton = ActionButton(Strings.Current.Get("S_b8784c8dd5"), () => { Notice.IsOpen = false; ApplyPill(); });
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
        Surface.Children.Add(Caption(settings.SystemMonitorEnabled ? Strings.Current.Get("S_e0d5501e79") : Strings.Current.Get("S_5b5d369ab2")));
        Surface.Children.Add(ActionButton(Strings.Current.Get("S_b291d66913"), () => App.Services.MainWindow?.SelectMenu("system")));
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
        Surface.Children.Add(Caption(Strings.Current.Get("S_9b16809c6b")));
        Row(Strings.Current.Get("S_6e4b376bd8"), nic);
        Switch(Strings.Current.Get("S_6d53f795ee"), settings.RecordTraffic, v => Commit(s => s.RecordTraffic = v, ApplyMonitor)).IsEnabled = settings.SystemMonitorEnabled;
        Surface.Children.Add(Caption(Strings.Current.Get("S_78826bbd65")));
        Row(Strings.Current.Get("S_ac2fac353c"), card);
        Switch(Strings.Current.Get("S_83e5ffaa0d"), settings.SensorsEnabled,
            v => Commit(s => s.SensorsEnabled = v, Configure)).IsEnabled = settings.SystemMonitorEnabled;
        Switch(Strings.Current.Get("S_d16e3a445d"), settings.NvidiaQuery,
            v => Commit(s => s.NvidiaQuery = v, ApplyMonitor)).IsEnabled = settings.SystemMonitorEnabled && settings.SensorsEnabled;
        Surface.Children.Add(Caption(Strings.Current.Get("S_5ba332e297"), 13));
        var status = Caption("", 13);
        Surface.Children.Add(status);
        Observe(() => status.Text = !settings.SensorsEnabled ? Strings.Current.Get("S_c9963f8f35") :
            !settings.SystemMonitorEnabled ? Strings.Current.Get("S_7a0fcf6872") : string.IsNullOrEmpty(MonitorService.SensorStatus) ? Strings.Current.Get("S_c3d5582bba") : MonitorService.SensorStatus);
        Surface.Children.Add(Caption(Strings.Current.Get("S_5ac9489c03")));
        Surface.Children.Add(Link(Pill));
        Surface.Children.Add(Link(Island));
        var clear = new Button { Content = Strings.Current.Get("S_7a4d62d2f8") };
        clear.Click += Clear;
        Surface.Children.Add(clear);
    }

    private static string LayoutLabel(int layout) => layout switch { 1 => Strings.Current.Get("S_78250ea0d5"), 2 => Strings.Current.Get("S_5d63d587b0"), _ => Strings.Current.Get("S_30714325cf") };

    private void BuildPill()
    {
        var settings = Preferences;
        Switch(Pill, settings.PillRequested, v => Commit(s => s.PillEnabled = v,
            settings.SystemMonitorEnabled && settings.MonitorItems != 0 ? ApplyMonitor : ApplyPill), true);
        var refresh = Preview(Pill);
        var hint = Caption("", 13);
        Surface.Children.Add(hint);
        Observe(() =>
        {
            refresh();
            hint.Text = !settings.PillRequested ? Strings.Current.Get("S_2c7156bb2a") :
                !settings.ShowTaskbarPill ? Strings.Current.Get("S_513af055c9") :
                settings.MonitorItems != settings.ActiveMetrics ? Strings.Current.Get("S_7d63fbadbd") : Strings.Current.Get("S_e897cdebe6");
        });
        Surface.Children.Add(Link(Monitor, settings.SystemMonitorEnabled ? Strings.Current.Get("S_037f09f489") : Strings.Current.Get("S_47c63f4ed8")));
        Surface.Children.Add(Caption(Strings.Current.Get("S_498a1e9333")));
        Choice(Strings.Current.Get("S_5b471a52b3"), Math.Clamp(settings.PillLayout, 0, 2), [Strings.Current.Get("S_30714325cf"),Strings.Current.Get("S_78250ea0d5"),Strings.Current.Get("S_5d63d587b0")], i => Commit(s => s.PillLayout = i, ApplyPill));
        Surface.Children.Add(Caption(Strings.Current.Get("S_1b6d868120"), 13));
        var warning = new Button { Content = Strings.Current.Get("S_0185f25ebd") };
        void Contrast()
        {
            warning.Visibility = (settings.PillTextColor == (TaskbarPillWindow.IsLightTheme() ? 1 : 2))
                ? Visibility.Visible : Visibility.Collapsed;
        }
        var color = Choice(Strings.Current.Get("S_f21ef4aba5"), Math.Clamp(settings.PillTextColor, 0, 2), [Strings.Current.Get("S_4ff4d4aa65"),Strings.Current.Get("S_485141ecbe"),Strings.Current.Get("S_ddeb3938b6")], i =>
        {
            Commit(s => s.PillTextColor = i, ApplyPill);
            Contrast();
        });
        warning.Click += (_, _) => color.SelectedIndex = 0;
        Contrast();
        Surface.Children.Add(warning);
        Order([Strings.Current.Get("S_4673a23061"), Strings.Current.Get("S_9e07e3c053"), "CPU", Strings.Current.Get("S_7d8f8c37ec"), "GPU", Strings.Current.Get("S_9e48d359fc"), Strings.Current.Get("S_d483523f72"), Strings.Current.Get("S_8be90bc4ce"), Strings.Current.Get("S_7186b9555c"), Strings.Current.Get("S_7ea04ed7f5")],
            settings.OrderedMetrics().ToList(), i => (settings.MonitorItems & (1 << i)) != 0,
            (order, selected) =>
            {
                var mask = selected.Aggregate(settings.MonitorItems & ~1023, (bits, i) => bits | (1 << i));
                var changed = settings.SystemMonitorEnabled && settings.PillRequested && mask != settings.MonitorItems;
                Commit(s => { s.PillOrder = order.ToArray(); s.MonitorItems = mask; }, changed ? ApplyMonitor : ApplyPill);
            });
    }

    private void Order(string[] labels, List<int> order, Func<int, bool> enabled, Action<List<int>, HashSet<int>> save)
    {
        Surface.Children.Add(Caption(Strings.Current.Get("S_4fafcaa28c")));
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
                var check = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Content = labels[key], IsChecked = selected.Contains(key), CanDrag = true };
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
                foreach (int delta in new[] { -1, 1 })
                {
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    int target = order.IndexOf(key) + delta;
                    var button = ActionButton(delta < 0 ? Strings.Current.Get("S_f853a70b12") : Strings.Current.Get("S_e75e8b4e5c"), () => Move(key, target));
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
        card.Items.Add(new ComboBoxItem { Content = Strings.Current.Get("S_7bde5dbc41") });
        int index = 0;
        foreach (var adapter in MonitorService.Adapters)
        {
            card.Items.Add(new ComboBoxItem { Content = adapter.Name + " · " + adapter.Prefix.Split('_')[1], Tag = adapter.Path });
            if (string.Equals(selected, adapter.Path, StringComparison.OrdinalIgnoreCase)) index = card.Items.Count - 1;
        }
        if (index == 0 && selected != null)
        {
            card.Items.Add(new ComboBoxItem { Content = Strings.Current.Get("S_9904f436c1"), Tag = selected });
            index = card.Items.Count - 1;
        }
        card.SelectedIndex = index;
    }

    private void PopulateAdapters(ComboBox network, string? selected, bool enumerate)
    {
        network.Items.Clear();
        network.Items.Add(new ComboBoxItem { Content = Strings.Current.Get("S_f5f0bdb105") });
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
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = Strings.Current.Get("S_6ed90d703f"),
            Content = Strings.Current.Get("S_69039e031e"),
            PrimaryButtonText = Strings.Current.Get("S_3755f56f2f"), CloseButtonText = Strings.Current.Get("S_4d0b4688c7"), DefaultButton = ContentDialogButton.Close };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await MonitorService.ClearHistoryAsync();
            ShowSavedFeedback(Strings.Current.Get("S_88e3fc98bf"));
        }
        catch (Exception ex) { Log.Warn(ex.Message); Error("清空失败，请检查流量库"); }
    }

}
