using VigilWatt.App.Localization;
using VigilWatt.App.Services;
using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Text;
using Windows.Graphics;
using Windows.UI;

namespace VigilWatt.App;

/// <summary>
/// 功 能： 桌面小组件：无边框悬浮卡片，纵向显示各设备电量，可拖动，不进 Alt-Tab/任务栏。
/// 2026/10/06 15:53:36 xliu
/// 完整论证见 docs/dev/runtime-pitfalls.md §14。
/// </summary>
public sealed partial class WidgetWindow : Window
{
    private bool _dragging;
    private int _dragOffsetX, _dragOffsetY;

    // 与 XAML 的 Root.Padding / ChipStack.Spacing 保持一致
    private const double PadH = 16, PadV = 14;
    private const double RowGap = 16;           // 行与行间距（= ChipStack.Spacing）
    private const double IconSize = 22;         // 设备识别图标方块边长
    private const double IconGap = 10;          // 图标与名称间距
    private const double RowInnerGap = 9;       // 名称行与电量条间距
    private const double BarHeight = 6;
    private const double LineHeight = IconSize; // 名称行行高由图标方块决定，行高确定就不需要运行时 Measure
    private const double RowHeight = IconSize + RowInnerGap + BarHeight;
    private const double NameMaxWidth = 200;    // 名称列上限（超出省略号），正常设备名都能放下
    private const double ChargeMarkWidth = 14;  // 充电标识 ⚡ 列宽度（13 号字近似，与列表页同款字符）
    private const double TagFontSize = 10;      // 来源徽标字号（与设备列表页一致）
    private const double TagPadH = 5;           // 来源徽标左右内边距
    private const double PointerFontSize = 11;  // 指标行字号（DPI / 档位 / 回报率）
    private const double PointerLineHeight = 16; // 11 号中文行高约 14.5，留 1.5 的余量免得切字脚
    private const double PointerGap = 9;        // 电量条与指标行的间距（同 RowInnerGap）

    private const double RowHeightWithPointer = RowHeight + PointerGap + PointerLineHeight;

    /// <summary>有指标的设备多一行；行高按设备算，所以窗口高度不是简单的"行数 × 常量"。</summary>
    private static double RowHeightOf(DeviceStatus d, DateTimeOffset now)
        => HasPointer(d, now) ? RowHeightWithPointer : RowHeight;

    private static bool HasPointer(DeviceStatus d, DateTimeOffset now)
        => PointerTelemetryFormatter.Metrics(d, now).Count > 0;

    /// <summary>前 <paramref name="count"/> 行（含行间距）的总高度。</summary>
    private static double RowsHeight(IReadOnlyList<DeviceStatus> devices, int count, DateTimeOffset now)
    {
        if (count <= 0) return 0;
        double h = 0;
        for (int i = 0; i < count; i++) h += RowHeightOf(devices[i], now);
        return h + (count - 1) * RowGap;
    }

    /// <summary>
    /// Win10 圆角半径（DIP）。比 Win11 大一圈是刻意的：
    /// Win10 的圆角完全由 XAML 绘制（抗锯齿、干净），大一点的弧线观感更接近现代磁贴。
    /// </summary>
    private const double Win10CornerRadiusDip = 16;

    /// <summary>Win10 兼容外壳是否生效（决定是否走透明窗口 + XAML 自绘圆角）。</summary>
    private readonly bool _win10Chrome;

    public WidgetWindow()
    {
        InitializeComponent();
        // Window 本身没有 DataContext；绑定要落在根 FrameworkElement 上。
        Root.DataContext = Strings.Current;
        _refreshHandler = RefreshQueued;

        Title = Strings.Current.Get("S_31cffd051e");
        AppWindow.Title = Title;

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            // 层级先按"普通窗口"起步，随后 ApplyDisplayMode 按设置覆盖（置顶 / 桌面）
            presenter.IsAlwaysOnTop = false;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        // WS_EX_TOOLWINDOW：不出现在 Alt-Tab 和任务栏
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var exStyle = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE,
            new IntPtr(exStyle.ToInt64() | Native.WS_EX_TOOLWINDOW));

        // Win10 走兼容外壳（透明窗口 + 恢复投影 + 大一号圆角）；Win11 保持原样
        _win10Chrome = WidgetCompat.NeedsTransparentChrome(Environment.OSVersion.Version.Build);
        if (_win10Chrome)
        {
            // XAML 里写死的 12 是 Win11 档；Win10 靠 XAML 自绘轮廓，半径大一圈弧线更立得住
            Root.CornerRadius = new CornerRadius(Win10CornerRadiusDip);
            ApplyWin10Chrome();
        }

        var s = App.Services.Settings;
        AppWindow.Move(new PointInt32((int)s.WidgetX, (int)s.WidgetY));
        // 层级：置顶 / 普通 / 桌面（窗口句柄已就绪，构造期就能应用）
        ApplyDisplayMode(s.WidgetDisplayMode);

        App.Services.Manager.DeviceUpdated += OnDeviceUpdated;
        App.Services.Manager.DevicesChanged += OnDevicesChanged;
        // 硬编码色值按主题分套，切主题要重画一遍
        Root.ActualThemeChanged += OnThemeChanged;
        Closed += OnClosed;

        // 透明背板要在窗口真正接上内容岛之后再补一次：构造期那一次不保证生效（贴片同理）
        Root.Loaded += (_, _) =>
        {
            if (_win10Chrome) ApplyWin10Chrome();
            // 内容指纹会跳过"没变化"的刷新，于是 DPI 变化不再顺带修正窗口尺寸，必须自己听
            if (!_rootHooked && Root.XamlRoot is { } xamlRoot)
            {
                _rootHooked = true;
                _lastScale = Scale;
                xamlRoot.Changed += OnXamlRootChanged;
            }
            RefreshContent();
        };
        RefreshContent();
    }

    /// <summary>只对缩放比例变化重画：尺寸变化是我们自己 Resize 引起的，跟着重画会来回打架。</summary>
    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (Math.Abs(Scale - _lastScale) < 0.01) return;
        _lastScale = Scale;
        RefreshContent();
    }

    // 小组件可反复开/关（设置页每次保存都 Close 后置 null）。订阅必须用命名方法并在 Closed 里解绑，
    // 否则旧实例被 Manager 强引用、回调叠加（见 docs/reviews/BACKLOG.md CR-09）。
    private void OnDeviceUpdated(DeviceStatus _) => RequestRefresh();
    private void OnDevicesChanged() => RequestRefresh();
    private void OnThemeChanged(FrameworkElement sender, object args) => RefreshContent();

    private int _refreshQueued;
    private readonly DispatcherQueueHandler _refreshHandler;

    /// <summary>上一次真正画出来的内容指纹：相同就整块跳过，不重建元素树（心跳补推每 30 秒来一次）。</summary>
    private string? _lastSignature;

    /// <summary>订阅过 XamlRoot.Changed 没有（Loaded 可能重复触发，不挡住会叠加回调）。</summary>
    private bool _rootHooked;

    /// <summary>上一次的缩放比例：只关心 DPI 变化，尺寸变化由 ResizeContent 自己引起。</summary>
    private double _lastScale;

    /// <summary>
    /// 合并刷新请求（CR-29）：一轮轮询会对 N 台设备各发一次 DeviceUpdated、外加一次 DevicesChanged，
    /// 逐个排队就是 N+1 次"清空 + 全量重建"。这里用 Interlocked 只保留一次待执行的刷新
    /// （与 TrayService.RequestUpdate 同一套路）。
    /// </summary>
    private void RequestRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        if (!DispatcherQueue.TryEnqueue(_refreshHandler))
            Interlocked.Exchange(ref _refreshQueued, 0);
    }

    private void RefreshQueued()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);   // 先复位再刷新：刷新期间来的请求不会被吞掉
        RefreshContent();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        App.Services.Manager.DeviceUpdated -= OnDeviceUpdated;
        App.Services.Manager.DevicesChanged -= OnDevicesChanged;
        Root.ActualThemeChanged -= OnThemeChanged;
        if (_rootHooked && Root.XamlRoot is { } xamlRoot) xamlRoot.Changed -= OnXamlRootChanged;
    }

    private double Scale => Root.XamlRoot?.RasterizationScale is > 0 ? Root.XamlRoot.RasterizationScale : 1.0;

    /// <summary>
    /// Win10 专用外壳：窗口表面全透明，圆角与卡片交给 XAML 画。
    /// ⚠ **别**在这里恢复 DWM 非客户区渲染——它会把整窗填成白底，与透明互斥，见 runtime-pitfalls §17.8。
    /// </summary>
    private void ApplyWin10Chrome()
    {
        try
        {
            TransparentWindowSurface.Apply(this);
        }
        catch (Exception ex)
        {
            // 外壳失败不能影响功能：窗口仍可用，只是没有透明
            Log.Warn($"小组件 Win10 外壳应用失败: {ex}");
        }
    }

    /// <summary>语言切换后更新标题并强制重建卡片：签名缓存不含语言，不清掉会继续显示旧文案。</summary>
    public void RefreshForLanguage()
    {
        Title = Strings.Current.Get("S_31cffd051e");
        AppWindow.Title = Title;
        _lastSignature = null;
        DispatcherQueue.TryEnqueue(RefreshContent);
    }

    private void RefreshContent()
    {
        // 本方法经 DispatcherQueue.TryEnqueue 调用，回调里未捕获的异常会绕过
        // Application.UnhandledException 直接 fail-fast（combase E_FAIL、进程静默消失），必须整体兜底
        try
        {
            RefreshContentCore();
        }
        catch (Exception ex)
        {
            Log.Warn($"小组件刷新失败: {ex}");
        }
    }

    private void RefreshContentCore()
    {
        var skin = SkinFor(Root.ActualTheme);
        var now = DateTimeOffset.Now;

        // 低电量优先：充电中/已满的排末尾，未知电量殿后，同级按名称保持稳定
        var devices = App.Services.Manager.Devices
            .Where(d => d.IsOnline)
            .Select(d => DevicePresentation.Apply(d, App.Services.Settings))
            .OrderBy(d => DeviceStatusFormatter.IsChargingOrFull(d.Charging))
            .ThenBy(d => d.BatteryPercent ?? 999)
            .ThenBy(d => d.DisplayName)
            .ToList();
        var iconKeys = devices.ToDictionary(
            device => device.Id,
            device => DevicePresentation.ResolveIcon(device, App.Services.Settings));

        var maxVisible = WidgetMaxDevicesOptions.Clamp(App.Services.Settings.WidgetMaxDevices);

        // 显示内容没变就不重建元素树：心跳每 30 秒补推一次、轮询每拍一次，重建整棵树的代价是肉眼可见的闪
        string signature = BuildSignature(devices, iconKeys, maxVisible, Root.ActualTheme, Scale, now);
        if (signature == _lastSignature) return;

        ChipStack.Children.Clear();

        if (devices.Count == 0)
        {
            ChipStack.Children.Add(new TextBlock
            {
                Text = Strings.Current.Get("S_fbaff846cc"),
                FontSize = 13,
                Height = LineHeight,
                Width = 100,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(skin.Text) { Opacity = 0.55 },
            });
            ResizeContent(PadH * 2 + 100 + 6, PadV * 2 + LineHeight + 2);
            _lastSignature = signature;
            return;
        }

        // 所有行共用同一行宽（取最宽者），名称左对齐、百分比右对齐
        double nameW = 0, rowW = 0;
        foreach (var d in devices)
        {
            double w = Math.Min(EstimateNameWidth(d.DisplayName), NameMaxWidth);
            if (w > nameW) nameW = w;
        }
        foreach (var d in devices)
        {
            // 充电行比放电行多一列 ⚡（列宽 + 该列两侧间距）；放电行的 ⚡ 列放空串，只占列间距。
            // 徽标（有线/2.4G/蓝牙/本机/未知）所有行恒定存在。
            double chargeW = DeviceStatusFormatter.IsCharging(d.Charging) ? ChargeMarkWidth : 0;
            double w = IconSize + IconGap + nameW + 10 + TagWidth(DeviceConnectionInfo.Label(d.Connection, d.Source)) + 10 + chargeW + 10 + PercentWidth(d);
            if (w > rowW) rowW = w;
        }

        foreach (var d in devices)
        {
            ChipStack.Children.Add(BuildRow(
                d,
                iconKeys.TryGetValue(d.Id, out var iconKey)
                    ? iconKey
                    : new ResolvedDeviceIcon(
                        BuiltInDeviceIconCatalog.GenericKey, null, DeviceIconColorMode.Original),
                rowW, skin, now));
        }

        // 一屏最多显示 MaxVisibleDevices 条（设置项，1~5，默认 3），多出来的靠滚轮查看。
        // 高度按 min(实际条数, 上限) 算：窗口尺寸因此**封顶**，设备增减不会让卡片一跳一跳。
        // 上限的 DIP 高度向上取整，避免滚动容器把最后一行切掉半个像素。
        var visibleRows = Math.Min(devices.Count, maxVisible);
        double visibleRowsH = Math.Ceiling(RowsHeight(devices, visibleRows, now));

        // 总宽补上 Root Border 的 1 DIP 边框线（两侧共 2）+ DPI 舍入余量，
        // 少算几个 DIP 最右侧的百分比列就会被窗口边缘裁掉
        ResizeContent(PadH * 2 + rowW + 6, PadV * 2 + visibleRowsH + 8);
        _lastSignature = signature;
    }

    /// <summary>只覆盖"画得出来的东西"：时间戳之类不进指纹，否则每拍都判定为变化。缩放比例要进——它决定窗口物理尺寸。</summary>
    private static string BuildSignature(
        IReadOnlyList<DeviceStatus> devices, IReadOnlyDictionary<string, ResolvedDeviceIcon> iconKeys,
        int maxVisible, ElementTheme theme, double scale, DateTimeOffset now)
    {
        var sb = new StringBuilder(64 + devices.Count * 48);
        sb.Append((int)theme).Append('|').Append(maxVisible).Append('|').Append(scale.ToString("0.###"))
          .Append('|').Append(devices.Count);
        foreach (var d in devices)
        {
            sb.Append('|').Append(d.Id)
              .Append(',').Append(d.DisplayName)
              .Append(',').Append((int)d.Kind)
              .Append(',').Append(iconKeys.TryGetValue(d.Id, out var iconKey)
                  ? $"{iconKey.BuiltInKey}:{iconKey.CustomAssetId}:{iconKey.CustomColorMode}"
                  : "-")
              .Append(',').Append((int)d.Source)
              .Append(',').Append((int)(d.Connection.Value ?? ConnectionKind.Unknown))
              .Append(',').Append((int)d.Charging)
              .Append(',').Append(d.BatteryPercent?.ToString() ?? "-")
              .Append(',').Append(PointerTelemetryFormatter.Summary(d, now) ?? "-");
        }
        return sb.ToString();
    }

    private void ResizeContent(double widthDip, double heightDip)
    {
        var scale = Scale;
        // 防御性下限：算出 NaN/负数时保底，避免 AppWindow.Resize 收到非法值
        AppWindow.Resize(new SizeInt32(
            (int)Math.Ceiling(Math.Max(40, widthDip) * scale),
            (int)Math.Ceiling(Math.Max(24, heightDip) * scale)));
        ClampToWorkArea();
    }

    /// <summary>
    /// 让窗口本身是圆角，只对 Win11 有效：Border 的 CornerRadius 只作用于卡片那一层，
    /// 窗口矩形背板会在四角把它糊住，所以窗口本身也要圆角。
    /// **Win10 不能走这里**（没有圆角 API，SetWindowRgn 对 DComp 无效），改由 XAML 自绘。
    /// </summary>
    private void ApplyRoundedCorner()
    {
        if (_win10Chrome) return;   // Win10 的圆角由 XAML 画，不碰窗口

        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            int pref = Native.DWMWCP_ROUND;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        }
        catch (Exception ex)
        {
            Log.Warn($"小组件圆角设置失败: {ex}");
        }
    }

    /// <summary>确保窗口完整落在最近显示器的工作区内。</summary>
    private void ClampToWorkArea()
    {
        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            var pos = AppWindow.Position;
            var size = AppWindow.Size;
            int x = Math.Clamp(pos.X, area.WorkArea.X, Math.Max(area.WorkArea.X, area.WorkArea.X + area.WorkArea.Width - size.Width));
            int y = Math.Clamp(pos.Y, area.WorkArea.Y, Math.Max(area.WorkArea.Y, area.WorkArea.Y + area.WorkArea.Height - size.Height));
            if (x != pos.X || y != pos.Y)
                AppWindow.Move(new PointInt32(x, y));
        }
        catch
        {
            // 显示器信息拿不到就算了
        }
    }

    /// <summary>13 号字下的近似文本宽度：CJK≈15px、ASCII≈8.5px（偏宽松，多余宽度变成名称与百分比之间的空隙）。</summary>
    private static double EstimateNameWidth(string text)
    {
        double w = 0;
        foreach (var ch in text) w += ch > 0x2E80 ? 15 : 8.5;
        return w;
    }

    /// <summary>16 号加粗下百分比文本的近似宽度（偏宽松：估小了会被窗口右缘裁掉）。</summary>
    private static double PercentWidth(DeviceStatus d) =>
        d.BatteryPercent.HasValue ? $"{d.BatteryPercent}%".Length * 11 : 22;

    /// <summary>徽标近似宽度（10 号字 + 左右内边距）：CJK≈10px、ASCII≈6px，偏宽松留余量。**按文案算**——「2.4G」与「有线」字数不同。</summary>
    private static double TagWidth(string label)
    {
        double w = TagPadH * 2;
        foreach (var ch in label) w += ch > 0x2E80 ? 10 : 6;
        return w;
    }

    private static UIElement BuildRow(
        DeviceStatus d, ResolvedDeviceIcon icon, double width, Skin skin, DateTimeOffset now)
    {
        var percent = d.BatteryPercent;
        var charging = DeviceStatusFormatter.IsCharging(d.Charging);
        // 进度条与百分比数字共用这一个状态色，两者永远同色（>50% 绿 / ≤50% 琥珀 / ≤20% 红 / 充电蓝）
        var stateColor = UiPalette.BatteryLevel(percent, charging);

        var row = new StackPanel { Spacing = RowInnerGap, Width = width };

        // 图标 Auto 列、名称 * 列自适应收缩（超长省略号）、来源徽标 Auto 列、充电标识 Auto 列、百分比 Auto 列，互不挤占。
        // 徽标与充电列在所有行恒定存在（不充电时放空串），五列结构一致，名称列宽与百分比右缘因此对得齐
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        line.Children.Add(icon.IsCustom
            ? App.Services.DeviceIcons.Boxed(icon, skin.IconFill, stateColor, IconSize)
            : DeviceIconFactory.Boxed(icon.BuiltInKey, skin.IconFill, skin.IconStroke, IconSize));

        var name = new TextBlock
        {
            Text = d.DisplayName,
            FontSize = 13,
            Height = LineHeight,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(skin.Text),
        };
        Grid.SetColumn(name, 1);
        line.Children.Add(name);

        // 徽标：与设备列表页同款彩色胶囊（蓝牙蓝 / 2.4G 紫 / 有线钢蓝 / 本机青）
        var sourceTag = BuildSourceTag(d);
        Grid.SetColumn(sourceTag, 2);
        line.Children.Add(sourceTag);

        // 充电标识：与设备列表页同款 ⚡（列表页由 Visibility 绑定 IsCharging 控制显隐；
        // 这里用空串占位，既保持五列结构对齐，又让 ⚡ 用与百分比/进度条相同的充电蓝色）
        var chargeMark = new TextBlock
        {
            Text = charging ? "⚡" : "",
            FontSize = 13,
            Height = LineHeight,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(stateColor),
        };
        Grid.SetColumn(chargeMark, 3);
        line.Children.Add(chargeMark);

        var percentText = new TextBlock
        {
            Text = percent.HasValue ? $"{percent}%" : "--",
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = new SolidColorBrush(stateColor),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(percentText, 4);
        line.Children.Add(percentText);
        row.Children.Add(line);

        // 电量条用自绘（Grid 轨道 + 定宽填充），ProgressBar 模板在这个高度下不渲染填充。
        // 轨道色不用 Resources 查找：DispatcherQueue 回调里的异常不走 UnhandledException，会直接 fail-fast
        var track = new Grid
        {
            Height = BarHeight,
            CornerRadius = new CornerRadius(BarHeight / 2),
            Background = new SolidColorBrush(skin.Track),
        };
        track.Children.Add(new Border
        {
            Width = width * Math.Clamp(percent ?? 0, 0, 100) / 100.0,
            HorizontalAlignment = HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(BarHeight / 2),
            Background = new SolidColorBrush(stateColor),
        });
        row.Children.Add(track);

        // 指标行：与设备列表页同一份分段（PointerMetric），只是这里用代码拼 Run 而不是 x:Bind
        var metrics = PointerTelemetryFormatter.Metrics(d, now);
        if (metrics.Count > 0) row.Children.Add(BuildPointerLine(metrics, skin));

        return row;
    }

    /// <summary>
    /// 指标行：标签按类别上色、数值跟主题文字色，未获取的项整段灰显。
    /// 颜色一律走 <see cref="UiPalette"/> 固定值——本方法在 DispatcherQueue 回调路径上跑，查 Resources 会 fail-fast。
    /// </summary>
    private static UIElement BuildPointerLine(IReadOnlyList<PointerMetric> metrics, Skin skin)
    {
        var line = new TextBlock
        {
            FontSize = PointerFontSize,
            Height = PointerLineHeight,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var textBrush = new SolidColorBrush(skin.Text);
        var gapBrush = new SolidColorBrush(skin.Text) { Opacity = 0.45 };

        for (int i = 0; i < metrics.Count; i++)
        {
            var metric = metrics[i];
            if (i > 0) line.Inlines.Add(new Run { Text = "  ·  ", Foreground = gapBrush });

            var labelColor = metric.IsKnown ? UiPalette.Metric(metric.Kind) : UiPalette.Offline;
            line.Inlines.Add(new Run
            {
                Text = metric.Label,
                Foreground = new SolidColorBrush(labelColor),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            });
            line.Inlines.Add(new Run
            {
                Text = " " + metric.Value,
                Foreground = metric.IsKnown ? textBrush : new SolidColorBrush(UiPalette.Offline),
            });
        }
        return line;
    }

    /// <summary>
    /// 徽标：彩色胶囊（文字=徽标色，底色=同色压淡），与设备列表页 <c>DevicesPage</c> 同款。
    /// 颜色走 <see cref="UiPalette.ConnectionTag"/> 固定值、不走 ThemeResource——
    /// 本方法在 DispatcherQueue 回调路径上跑，查 Resources 抛异常会直接 fail-fast（同 <see cref="Skin"/> 的理由）。
    /// </summary>
    private static FrameworkElement BuildSourceTag(DeviceStatus device)
    {
        var color = UiPalette.ConnectionTag(device.Connection, device.Source);
        return new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(TagPadH, 1.5, TagPadH, 1.5),
            Background = new SolidColorBrush(UiPalette.Tint(color)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = DeviceConnectionInfo.Label(device.Connection, device.Source),
                FontSize = TagFontSize,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(color),
            },
        };
    }

    /// <summary>
    /// 小组件配色。全部硬编码、按主题分两套：ResizeContent 路径由 DispatcherQueue 回调驱动，
    /// 那里查 Resources 抛异常会直接 fail-fast，所以状态色一律不走 ThemeResource。
    /// </summary>
    private readonly record struct Skin(
        Color Track,
        Color IconFill,
        Color IconStroke,
        Color Text);

    private static Skin SkinFor(ElementTheme theme) => theme == ElementTheme.Dark
        ? new Skin(
            Track: Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF),
            IconFill: Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
            IconStroke: Color.FromArgb(0xFF, 0xD2, 0xD2, 0xD2),
            Text: Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF))
        : new Skin(
            Track: Color.FromArgb(0x16, 0x00, 0x00, 0x00),
            IconFill: Color.FromArgb(0x0F, 0x00, 0x00, 0x00),
            IconStroke: Color.FromArgb(0xFF, 0x5F, 0x5E, 0x5A),
            Text: Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F));

    /// <summary>右键菜单：与托盘同一条 Win32 原生菜单路径（不依赖窗口激活，点别处即关，见 runtime-pitfalls §18）。</summary>
    private void Root_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var pos = Native.GetCursorPos();
        AppPopupMenu.Show(WinRT.Interop.WindowNative.GetWindowHandle(this), pos.X, pos.Y,
            onRefresh: RefreshFromMenu, onCloseWidget: CloseFromMenu);
    }

    private void RefreshFromMenu() => _ = RefreshFromMenuAsync();

    /// <summary>右键「刷新」：与主界面刷新同义（全量匹配），跑完再按最新状态重画。</summary>
    private async Task RefreshFromMenuAsync()
    {
        try
        {
            await App.Services.Manager.RequestPollAsync(fullMatch: true);
        }
        catch (Exception ex)
        {
            Log.Error("小组件手动刷新失败", ex);
        }
        RequestRefresh();
    }

    /// <summary>右键「关闭小组件」：与设置页关掉开关一致，落盘后关闭窗口，重启不会再出现。</summary>
    private void CloseFromMenu()
    {
        var settings = App.Services.Settings;
        settings.WidgetEnabled = false;
        if (!settings.Save())
            Log.Warn("关闭小组件：设置保存失败，本次仍关闭窗口");
        App.Services.Widget = null;
        Close();
    }

    // ---------- 显示模式 ----------

    /// <summary>
    /// 设置保存后的即时生效入口：重新应用层级 + 重算窗口高度（最多显示条数可能变了）。
    /// 由设置页在已存在小组件时调用。
    /// </summary>
    public void RefreshFromSettings()
    {
        var s = App.Services.Settings;
        ApplyDisplayMode(s.WidgetDisplayMode);
        RefreshContent();
    }

    /// <summary>
    /// 应用窗口层级。可重复调用，每次先复位再设，避免从"置顶"切到"桌面"时残留 TOPMOST 标记。
    /// Topmost/Normal 走 `OverlappedPresenter.IsAlwaysOnTop`；Desktop 同样不置顶，再用
    /// `SetWindowPos(HWND_BOTTOM)` 压到 Z 序最底。
    ///
    /// ⚠ Desktop 档**不能**用 `IsAlwaysOnTop` 的反面做：它只认识"置顶/非置顶"，表达不了"沉到最底"。
    /// </summary>
    public void ApplyDisplayMode(string? mode)
    {
        var resolved = WidgetDisplayMode.Normalize(mode);
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            if (AppWindow.Presenter is OverlappedPresenter presenter)
                presenter.IsAlwaysOnTop = resolved == WidgetDisplayMode.Topmost;

            if (resolved == WidgetDisplayMode.Desktop)
            {
                Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            else
            {
                // 从桌面档切回来时要显式脱离 bottom：HWND_TOP + NOACTIVATE 把它抬回普通层，
                // 既不抢焦点，也不会在 Topmost 档下和 IsAlwaysOnTop 打架。
                Native.SetWindowPos(hwnd, Native.HWND_TOP, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"小组件显示模式应用失败({resolved}): {ex.Message}");
        }
    }

    // ---------- 拖动 ----------

    private void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // 仅左键拖动；右键走 Root_RightTapped（Win32 原生菜单）
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        Root.CapturePointer(e.Pointer);
        var pos = Native.GetCursorPos();
        _dragOffsetX = pos.X - AppWindow.Position.X;
        _dragOffsetY = pos.Y - AppWindow.Position.Y;
    }

    private void Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var pos = Native.GetCursorPos();
        AppWindow.Move(new PointInt32(pos.X - _dragOffsetX, pos.Y - _dragOffsetY));
    }

    private void Root_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Root.ReleasePointerCapture(e.Pointer);

        ClampToWorkArea();
        // 拖到另一块显示器时 DPI 会变，圆角半径的物理像素值要跟着重算
        ApplyRoundedCorner();
        var s = App.Services.Settings;
        s.WidgetX = AppWindow.Position.X;
        s.WidgetY = AppWindow.Position.Y;
        s.Save();
    }
}
