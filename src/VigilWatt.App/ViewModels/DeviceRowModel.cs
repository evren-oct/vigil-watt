using System.ComponentModel;
using System.Runtime.CompilerServices;
using VigilWatt.App.Services;
using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace VigilWatt.App.ViewModels;

/// <summary>
/// 功 能： 设备列表行（可变 + 属性通知，原地更新；Brush 在 UI 线程的刷新路径里创建）。
/// 2026/10/06 15:53:36 xliu
/// 不重建对象：替换集合元素会让 ListView 回收容器、整行闪一下（runtime-pitfalls.md §25）；详情行含指针指标与剩余时间。
/// </summary>
public sealed class DeviceRowModel : INotifyPropertyChanged
{
    /// <summary>不可能被算出来的颜色，只用来表示"这一项还没赋过值"。透明色不会被任何状态色命中。</summary>
    private static readonly Color Unset = Color.FromArgb(0, 0, 0, 0);

    // 指标标签色只可能在"三色 + 灰"之间切换，按索引存一份就不必每次比 Brush 引用
    private readonly Color[] _labelColors = [Unset, Unset, Unset];
    private readonly Brush[] _labelBrushes = new Brush[3];
    private readonly Color[] _valueColors = new Color[3];
    private readonly Brush[] _valueBrushes = new Brush[3];

    private string _name = "";
    private string _percentText = "----";
    private string _percentNumber = "----";
    private string _percentUnit = "";
    private string _sourceText = "";
    private string _receiverText = "";
    private string? _receiverIconKey;
    private string _subText = "";
    private string _dpiLabel = "";
    private string _dpiValue = "";
    private string _levelSeparator = "";
    private string _levelLabel = "";
    private string _levelValue = "";
    private string _rateSeparator = "";
    private string _rateLabel = "";
    private string _rateValue = "";
    private ResolvedDeviceIcon _icon = new(
        BuiltInDeviceIconCatalog.GenericKey, null, DeviceIconColorMode.Original);
    private Color _iconColor;
    private Color _sourceColor = Unset;
    private Color _receiverIconColor = Unset;
    private Color _progressColor = Unset;
    // null 是合法值（正常态用主题前景色），所以初始必须给 Unset——否则首帧被判"没变化"，
    // 刷子会停在构造函数里那个灰色，百分比一直是灰的（2026-11-07 回归，见 runtime-pitfalls §25）
    private Color? _percentColor = Unset;
    private double _progress;
    private bool _hasPointer;
    private bool _hasReceiver;
    private bool _isCharging;
    private bool _isOnline = true;
    private Brush _sourceBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _sourceBackgroundBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _receiverBackgroundBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _receiverBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _progressBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _percentBrush = UiPalette.Brush(UiPalette.Offline);

    public DeviceRowModel()
    {
        for (int i = 0; i < _labelBrushes.Length; i++)
        {
            _labelBrushes[i] = UiPalette.Brush(UiPalette.Offline);
            _valueBrushes[i] = UiPalette.Brush(UiPalette.Offline);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; private set; } = "";

    /// <summary>行首图标只存值，由模板里的 <see cref="Controls.DeviceIconPresenter"/> 现画：
    /// 存画好的元素会让复用行把它带进第二个容器（docs/dev/runtime-pitfalls.md §22）。</summary>
    public ResolvedDeviceIcon Icon { get => _icon; private set => Set(ref _icon, value); }

    public Color IconColor { get => _iconColor; private set => Set(ref _iconColor, value); }

    public string Name { get => _name; private set => Set(ref _name, value); }

    public string PercentText { get => _percentText; private set => Set(ref _percentText, value); }

    /// <summary>百分比数字（不含 %）：与单位分开排版，数字 22 号、单位 13 号。</summary>
    public string PercentNumber { get => _percentNumber; private set => Set(ref _percentNumber, value); }

    /// <summary>百分比单位：无读数时为空串，不把 "----" 写成 "----%"。</summary>
    public string PercentUnit { get => _percentUnit; private set => Set(ref _percentUnit, value); }

    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    public string SourceText { get => _sourceText; private set => Set(ref _sourceText, value); }

    /// <summary>体系标签（Bolt / Unifying）：目录没登记展示名就是空串，行里不占位。</summary>
    public string ReceiverText { get => _receiverText; private set => Set(ref _receiverText, value); }

    /// <summary>体系图标 key：目录声明（wireless / lightning / multi），空值时不画图标。</summary>
    public string? ReceiverIconKey { get => _receiverIconKey; private set => Set(ref _receiverIconKey, value); }

    /// <summary>体系图标描边色：跟链路同色，不另起一套配色。</summary>
    public Color ReceiverIconColor { get => _receiverIconColor; private set => Set(ref _receiverIconColor, value); }

    public bool HasReceiver { get => _hasReceiver; private set => Set(ref _hasReceiver, value); }

    /// <summary>详情副行：协议 · 剩余时间 · 更新时间（离线写最后已知）。</summary>
    public string SubText { get => _subText; private set => Set(ref _subText, value); }

    /// <summary>指针遥测整行是否有内容；false 时整行折叠（键盘/耳机/本机电量不该多出一条空行）。</summary>
    public bool HasPointer { get => _hasPointer; private set => Set(ref _hasPointer, value); }

    public string DpiLabel { get => _dpiLabel; private set => Set(ref _dpiLabel, value); }
    public string DpiValue { get => _dpiValue; private set => Set(ref _dpiValue, value); }
    public string LevelSeparator { get => _levelSeparator; private set => Set(ref _levelSeparator, value); }
    public string LevelLabel { get => _levelLabel; private set => Set(ref _levelLabel, value); }
    public string LevelValue { get => _levelValue; private set => Set(ref _levelValue, value); }
    public string RateSeparator { get => _rateSeparator; private set => Set(ref _rateSeparator, value); }
    public string RateLabel { get => _rateLabel; private set => Set(ref _rateLabel, value); }
    public string RateValue { get => _rateValue; private set => Set(ref _rateValue, value); }

    /// <summary>指标标签色：已获取用类别色，未获取统一灰。数值一律用主题前景色，不参与上色。</summary>
    public Brush DpiLabelBrush => _labelBrushes[0];
    public Brush LevelLabelBrush => _labelBrushes[1];
    public Brush RateLabelBrush => _labelBrushes[2];

    /// <summary>指标数值色：已获取 = 主题前景色，未获取 = 灰（"未获取"不该比真值还显眼）。</summary>
    public Brush DpiValueBrush => _valueBrushes[0];
    public Brush LevelValueBrush => _valueBrushes[1];
    public Brush RateValueBrush => _valueBrushes[2];

    public bool IsCharging { get => _isCharging; private set => Set(ref _isCharging, value); }

    /// <summary>只有离线设备能删：在线设备删掉等于藏起来，插件下一轮又会报回来。</summary>
    public bool IsOnline { get => _isOnline; private set => Set(ref _isOnline, value); }

    /// <summary>连接徽标文字色（有线钢蓝 / 2.4G 紫 / 蓝牙蓝 / 本机青 / 未知灰）。</summary>
    public Brush SourceBrush { get => _sourceBrush; private set => Set(ref _sourceBrush, value); }

    /// <summary>连接徽标胶囊底色（同色压淡）。</summary>
    public Brush SourceBackgroundBrush { get => _sourceBackgroundBrush; private set => Set(ref _sourceBackgroundBrush, value); }

    /// <summary>体系标签底色：中性灰，避免和链路徽标的来源色抢注意力。</summary>
    public Brush ReceiverBackgroundBrush { get => _receiverBackgroundBrush; private set => Set(ref _receiverBackgroundBrush, value); }

    /// <summary>体系标签文字色：中性灰，不再跟链路色；链路徽标才承载来源色。</summary>
    public Brush ReceiverBrush { get => _receiverBrush; private set => Set(ref _receiverBrush, value); }

    /// <summary>电量条着色：充电蓝 / 低电红 / 中等橙 / 正常绿 / 离线灰。</summary>
    public Brush ProgressBrush { get => _progressBrush; private set => Set(ref _progressBrush, value); }

    /// <summary>百分比文字：按电量状态取色（良好绿 / 中等橙 / 低电红 / 充电蓝 / 离线灰）。
    /// 注意 x:Bind 绑 null 会压掉样式默认前景导致文字不可见，此属性必须非空。</summary>
    public Brush PercentBrush { get => _percentBrush; private set => Set(ref _percentBrush, value); }

    /// <summary>
    /// 把一台设备的当前状态写进本行。只对真正变了的字段发通知——轮询每拍都会调它，
    /// 值没变就不该产生任何布局开销。
    /// </summary>
    public void Update(
        DeviceStatus source, AppSettings settings, RemainingTimeEstimateResult remainingTime, DateTimeOffset now)
    {
        var d = DevicePresentation.Apply(source, settings);
        var percent = d.BatteryPercent;
        bool charging = DeviceStatusFormatter.IsCharging(d.Charging);
        bool online = d.IsOnline;

        Id = d.Id;
        Name = d.DisplayName;
        Icon = DevicePresentation.ResolveIcon(d, settings);
        IconColor = online ? UiPalette.BatteryLevel(percent, charging) : UiPalette.Offline;
        // 无读数用 "----"：与 "100%" 同宽，右对齐时不会和相邻行差半个字
        PercentText = DeviceStatusFormatter.PercentText(percent, "----");
        PercentNumber = percent?.ToString() ?? "----";
        PercentUnit = percent.HasValue ? "%" : "";
        Progress = percent ?? 0;
        // 颜色先就位：体系图标与文本同一拍更新，晚一拍会闪一下透明或旧色
        // 离线徽标必须变灰并标"最后"，不能把历史链路显示成当前连接（M4-3B-2C-4）
        SetSourceColor(online ? UiPalette.ConnectionTag(d.Connection, d.Source) : UiPalette.Offline);
        SourceText = DeviceConnectionInfo.Badge(d.Connection, d.Source, online);
        ReceiverText = DeviceConnectionInfo.ReceiverLabel(d.Receiver) ?? "";
        ReceiverIconKey = DeviceConnectionInfo.ReceiverIconKey(d.Receiver);
        HasReceiver = ReceiverText.Length > 0;
        SubText = BuildSubText(d, remainingTime);
        IsCharging = charging;
        IsOnline = online;

        SetProgressColor(online ? UiPalette.BatteryLevel(percent, charging) : UiPalette.Offline);
        SetPercentColor(online ? UiPalette.BatteryLevel(percent, charging) : UiPalette.Offline);
        ReceiverBrush = Tertiary;
        ReceiverBackgroundBrush = ThemeBrush("AppNeutralPillFillBrush",
            UiPalette.Brush(UiPalette.Tint(UiPalette.Offline, 0x1A)));
        ReceiverIconColor = TertiaryColor;
        ApplyMetrics(PointerTelemetryFormatter.Metrics(d, now));
    }

    /// <summary>详情副行：协议 · 剩余时间 · 更新时刻；离线不写"估算原因"，改标最后已知。</summary>
    private static string BuildSubText(DeviceStatus d, RemainingTimeEstimateResult remaining)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(d.Protocol)) parts.Add(d.Protocol);
        if (!d.IsOnline)
        {
            parts.Add("离线");
            parts.Add($"最后已知 {d.LastUpdated:MM-dd HH:mm}");
            return string.Join(" · ", parts);
        }
        if (d.Charging == ChargingState.Charging) parts.Add("充电中");
        else if (d.Charging == ChargingState.Full) parts.Add("已充满");
        if (remaining.IsAvailable)
            parts.Add($"约{RemainingTimeEstimator.FormatWithTotalHours(remaining.Remaining!.Value)}剩余");
        else if (remaining.Reason is not (RemainingTimeUnavailableReason.Charging
                     or RemainingTimeUnavailableReason.Full
                     or RemainingTimeUnavailableReason.Disabled))
            parts.Add(remaining.Explain());
        parts.Add($"更新于 {d.LastUpdated:HH:mm:ss}");
        return string.Join(" · ", parts);
    }

    /// <summary>三个指标各自可能缺项：缺的那段写成空串，XAML 里就没有多余的分隔点。</summary>
    private void ApplyMetrics(IReadOnlyList<PointerMetric> metrics)
    {
        bool hasDpi = TryMetric(metrics, PointerMetricKind.Dpi, out var dpi);
        bool hasLevel = TryMetric(metrics, PointerMetricKind.Level, out var level);
        bool hasRate = TryMetric(metrics, PointerMetricKind.Rate, out var rate);

        HasPointer = metrics.Count > 0;
        DpiLabel = hasDpi ? dpi.Label : "";
        DpiValue = hasDpi ? dpi.Value : "";
        LevelSeparator = hasLevel && hasDpi ? " · " : "";
        LevelLabel = hasLevel ? level.Label : "";
        LevelValue = hasLevel ? level.Value : "";
        RateSeparator = hasRate && (hasDpi || hasLevel) ? " · " : "";
        RateLabel = hasRate ? rate.Label : "";
        RateValue = hasRate ? rate.Value : "";

        SetLabelBrush(0, dpi.IsKnown);
        SetLabelBrush(1, level.IsKnown);
        SetLabelBrush(2, rate.IsKnown);
        SetValueBrush(0, dpi.IsKnown);
        SetValueBrush(1, level.IsKnown);
        SetValueBrush(2, rate.IsKnown);
    }

    /// <summary>按类别取指标：三项顺序固定但可能缺项（未声明能力的字段不出现）。</summary>
    private static bool TryMetric(
        IReadOnlyList<PointerMetric> metrics, PointerMetricKind kind, out PointerMetric metric)
    {
        for (int i = 0; i < metrics.Count; i++)
        {
            if (metrics[i].Kind != kind) continue;
            metric = metrics[i];
            return true;
        }
        metric = default;
        return false;
    }

    private void SetSourceColor(Color color)
    {
        if (_sourceColor == color) return;
        _sourceColor = color;
        SourceBrush = UiPalette.Brush(color);
        SourceBackgroundBrush = UiPalette.Brush(UiPalette.Tint(color));
    }

    private void SetProgressColor(Color color)
    {
        if (_progressColor == color) return;
        _progressColor = color;
        ProgressBrush = UiPalette.Brush(color);
    }

    private void SetPercentColor(Color color)
    {
        if (Nullable.Equals(_percentColor, color)) return;
        _percentColor = color;
        PercentBrush = UiPalette.Brush(color);
    }

    private void SetLabelBrush(int index, bool known)
    {
        var color = known ? UiPalette.Metric((PointerMetricKind)index) : UiPalette.Offline;
        if (_labelColors[index] == color) return;
        _labelColors[index] = color;
        _labelBrushes[index] = UiPalette.Brush(color);
        Raise(index switch
        {
            0 => nameof(DpiLabelBrush),
            1 => nameof(LevelLabelBrush),
            _ => nameof(RateLabelBrush),
        });
    }

    /// <summary>比 Color 不比 Brush：<see cref="UiPalette.Brush"/> 每次都 new，比引用永远不等。</summary>
    private void SetValueBrush(int index, bool known)
    {
        var color = known ? PrimaryColor : UiPalette.Offline;
        if (_valueColors[index] == color) return;
        _valueColors[index] = color;
        _valueBrushes[index] = UiPalette.Brush(color);
        Raise(index switch
        {
            0 => nameof(DpiValueBrush),
            1 => nameof(LevelValueBrush),
            _ => nameof(RateValueBrush),
        });
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static Brush Tertiary =>
        Application.Current.Resources["TextFillColorTertiaryBrush"] as Brush ?? UiPalette.Brush(UiPalette.Offline);

    private static Color PrimaryColor =>
        (Application.Current.Resources["TextFillColorPrimaryBrush"] as SolidColorBrush)?.Color
        ?? Color.FromArgb(255, 80, 80, 80);

    private static Color TertiaryColor =>
        (Application.Current.Resources["TextFillColorTertiaryBrush"] as SolidColorBrush)?.Color
        ?? Color.FromArgb(255, 80, 80, 80);

    private static Brush ThemeBrush(string key, Brush fallback) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : fallback;
}
