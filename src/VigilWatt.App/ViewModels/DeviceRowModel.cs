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

using VigilWatt.App.Localization;
namespace VigilWatt.App.ViewModels;

/// <summary>
/// 功 能： 设备列表行（可变 + 属性通知，原地更新；Brush 在 UI 线程的刷新路径里创建）。
/// 2026/10/06 15:53:36 xliu
/// 不重建对象：替换集合元素会让 ListView 回收容器、整行闪一下（runtime-pitfalls.md §25）；副行只留一行摘要。
/// </summary>
public sealed class DeviceRowModel : INotifyPropertyChanged
{
    /// <summary>不可能被算出来的颜色，只用来表示"这一项还没赋过值"。透明色不会被任何状态色命中。</summary>
    private static readonly Color Unset = Color.FromArgb(0, 0, 0, 0);

    private string _name = "";
    private string _metaText = "";
    private string _percentNumber = "----";
    private string _sourceText = "";
    private string _receiverText = "";
    private string? _receiverIconKey;
    private ResolvedDeviceIcon _icon = new(
        BuiltInDeviceIconCatalog.GenericKey, null, DeviceIconColorMode.Original);
    private Color _iconColor;
    private Color _sourceColor = Unset;
    private Color _receiverIconColor = Unset;
    private Color _statusColor = Unset;
    private double _percentValue;
    private bool _hasMeta;
    private bool _hasReading;
    private bool _hasReceiver;
    private bool _isCharging;
    private bool _isOnline = true;
    private Brush _sourceBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _sourceBackgroundBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _receiverBackgroundBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _receiverBrush = UiPalette.Brush(UiPalette.Offline);
    private Brush _statusBrush = UiPalette.Brush(UiPalette.Offline);

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; private set; } = "";

    /// <summary>行首图标只存值，由模板里的 <see cref="Controls.DeviceIconPresenter"/> 现画：
    /// 存画好的元素会让复用行把它带进第二个容器（docs/dev/runtime-pitfalls.md §22）。</summary>
    public ResolvedDeviceIcon Icon { get => _icon; private set => Set(ref _icon, value); }

    public Color IconColor { get => _iconColor; private set => Set(ref _iconColor, value); }

    public string Name { get => _name; private set => Set(ref _name, value); }

    /// <summary>电量环心的数字（不带 %，环本身已表达电量）：无读数时是 "----"，不写成 "----%"。</summary>
    public string PercentNumber { get => _percentNumber; private set => Set(ref _percentNumber, value); }

    /// <summary>电量环弧长百分比（0~100）；没有读数时为 0，画不画弧由 <see cref="HasReading"/> 决定。</summary>
    public double PercentValue { get => _percentValue; private set => Set(ref _percentValue, value); }

    /// <summary>是否有电量读数：false 时电量环只画轨道，数字显示 "----"（不拿 0% 冒充没读到）。</summary>
    public bool HasReading { get => _hasReading; private set => Set(ref _hasReading, value); }

    public string SourceText { get => _sourceText; private set => Set(ref _sourceText, value); }

    /// <summary>体系标签（Bolt / Unifying）：目录没登记展示名就是空串，行里不占位。</summary>
    public string ReceiverText { get => _receiverText; private set => Set(ref _receiverText, value); }

    /// <summary>体系图标 key：目录声明（wireless / lightning / multi），空值时不画图标。</summary>
    public string? ReceiverIconKey { get => _receiverIconKey; private set => Set(ref _receiverIconKey, value); }

    /// <summary>体系图标描边色：跟链路同色，不另起一套配色。</summary>
    public Color ReceiverIconColor { get => _receiverIconColor; private set => Set(ref _receiverIconColor, value); }

    public bool HasReceiver { get => _hasReceiver; private set => Set(ref _hasReceiver, value); }

    /// <summary>副行摘要：状态/剩余时间在前，指针指标随后；整行统一中性灰（ui-style.md §4）。</summary>
    public string MetaText { get => _metaText; private set => Set(ref _metaText, value); }

    /// <summary>副行为空时折叠，整行保持单行高度（没有剩余估算也没有指针指标的设备）。</summary>
    public bool HasMeta { get => _hasMeta; private set => Set(ref _hasMeta, value); }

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

    /// <summary>电量环取色：充电蓝 / 低电红 / 中等橙 / 正常绿 / 离线灰（与百分比、⚡ 同一把尺子）。</summary>
    public Color StatusColor => _statusColor;

    /// <summary>百分比文字与 ⚡ 的着色：与 <see cref="StatusColor"/> 同色。
    /// 注意 x:Bind 绑 null 会压掉样式默认前景导致文字不可见，此属性必须非空。</summary>
    public Brush StatusBrush { get => _statusBrush; private set => Set(ref _statusBrush, value); }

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
        var statusColor = online ? UiPalette.BatteryLevel(percent, charging) : UiPalette.Offline;

        Id = d.Id;
        Name = d.DisplayName;
        Icon = DevicePresentation.ResolveIcon(d, settings);
        IconColor = statusColor;
        PercentNumber = percent?.ToString() ?? "----";
        PercentValue = percent ?? 0;
        HasReading = percent.HasValue;
        SetStatusColor(statusColor);
        // 颜色先就位：体系图标与文本同一拍更新，晚一拍会闪一下透明或旧色
        // 离线徽标必须变灰并标"最后"，不能把历史链路显示成当前连接（M4-3B-2C-4）
        SetSourceColor(online ? UiPalette.ConnectionTag(d.Connection, d.Source) : UiPalette.Offline);
        SourceText = DeviceConnectionInfo.Badge(d.Connection, d.Source, online);
        ReceiverText = DeviceConnectionInfo.ReceiverLabel(d.Receiver) ?? "";
        ReceiverIconKey = DeviceConnectionInfo.ReceiverIconKey(d.Receiver);
        HasReceiver = ReceiverText.Length > 0;
        var meta = BuildMetaText(d, remainingTime, now);
        MetaText = meta;
        HasMeta = meta.Length > 0;
        IsCharging = charging;
        IsOnline = online;

        ReceiverBrush = Tertiary;
        ReceiverBackgroundBrush = ThemeBrush("AppNeutralPillFillBrush",
            UiPalette.Brush(UiPalette.Tint(UiPalette.Offline, 0x1A)));
        ReceiverIconColor = TertiaryColor;
    }

    /// <summary>副行摘要：状态/剩余时间在前，指针指标按 DPI → 档位 → 回报率追加；离线不显示指标。</summary>
    private static string BuildMetaText(DeviceStatus d, RemainingTimeEstimateResult remaining, DateTimeOffset now)
    {
        if (!d.IsOnline) return Strings.Current.Format("S_b98799630f", d.LastUpdated);

        var parts = new List<string>(4);
        if (d.Charging == ChargingState.Charging) parts.Add(Strings.Current.Get("S_cdea9cf90d"));
        else if (d.Charging == ChargingState.Full) parts.Add(Strings.Current.Get("S_078cbc36e3"));
        else if (remaining.IsAvailable)
            parts.Add(Strings.Current.Format("S_44a28ed449", RemainingTimeEstimator.FormatWithTotalHours(remaining.Remaining!.Value)));
        else if (!d.BatteryPercent.HasValue)
            parts.Add(Strings.Current.Get("S_0a468adf3d"));

        foreach (var metric in PointerTelemetryFormatter.Metrics(d, now))
            parts.Add($"{metric.Label} {metric.Value}");
        return string.Join(" · ", parts);
    }

    private void SetSourceColor(Color color)
    {
        if (_sourceColor == color) return;
        _sourceColor = color;
        SourceBrush = UiPalette.Brush(color);
        SourceBackgroundBrush = UiPalette.Brush(UiPalette.Tint(color));
    }

    private void SetStatusColor(Color color)
    {
        if (_statusColor == color) return;
        _statusColor = color;
        Raise(nameof(StatusColor));
        StatusBrush = UiPalette.Brush(color);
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

    private static Color TertiaryColor =>
        (Application.Current.Resources["TextFillColorTertiaryBrush"] as SolidColorBrush)?.Color
        ?? Color.FromArgb(255, 80, 80, 80);

    private static Brush ThemeBrush(string key, Brush fallback) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : fallback;
}
