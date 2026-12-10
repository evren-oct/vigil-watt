using System.Runtime.InteropServices;
using VigilWatt.App.Services;
using VigilWatt.App.Views;
using VigilWatt.Core.Utils;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Microsoft.UI.Xaml.Media.Animation;

namespace VigilWatt.App;
/// <summary>
/// 功 能： 主窗口，在设备、统计、历史、设置和关于之间切换。
/// 2026/10/06 15:53:36 xliu
/// </summary>

public sealed partial class MainWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hwnd);

    private const double MinWindowWidth = 640;
    private const double MinWindowHeight = 480;

    private readonly IntPtr _hwnd;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _saveSizeTimer;
    private bool _firstNavigation = true;

    public MainWindow()
    {
        InitializeComponent();

        Title = "VigilWatt";
        AppWindow.Title = "VigilWatt";
        ApplyWindowIcon();
        VersionHeader.Content = $"v{GetType().Assembly.GetName().Version?.ToString(3) ?? "—"}";
        // 尺寸记在设置里（DIP），位置每次启动都居中到记住的那块屏 —— 交给系统的默认位置会逐次偏移
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        PlaceCentered(LoadSavedWidth(), LoadSavedHeight());
        HookSizePersistence();

            // 标题栏融入内容：Win11 / Win10 都做，与背景材质无关。
            // 旧版塞在 MicaController.IsSupported() 分支里，于是 Win10 上系统照常画标准标题栏，
            // 而内容区的 AppTitleBar 又画一遍应用名 —— 窗口里出现两个标题（"Win10 不好看"的头号原因）。
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        ApplyBackdrop();
        SyncTitleBarButtonColors();
        Activated += (_, _) => App.OnMainWindowActivated();
        Root.Loaded += (_, _) => SyncTitleBarButtonColors();
        Root.ActualThemeChanged += (_, _) => SyncTitleBarButtonColors();

        // 关闭按钮 = 隐藏到托盘
        AppWindow.Closing += (s, e) =>
        {
            e.Cancel = true;
            HideToTray();
        };

        // 初次进入设备页
        ContentFrame.Navigate(typeof(DevicesPage));
    }

    /// <summary>隐藏到托盘并安排一次工作集修剪：用户 2026-11-25 明确，隐藏后要的就是任务管理器那个数字。</summary>
    public void HideToTray()
    {
        AppWindow.Hide();
        WorkingSetTrim.Queue();
    }

    /// <summary>读回上次的宽（DIP）；缺失或异常值回落到 800。</summary>
    private static double LoadSavedWidth()
        => Math.Clamp(App.Services.Settings.WindowWidth is > 0 ? App.Services.Settings.WindowWidth : 800,
            MinWindowWidth, 10000);

    /// <summary>读回上次的高（DIP）；缺失或异常值回落到 600。</summary>
    private static double LoadSavedHeight()
        => Math.Clamp(App.Services.Settings.WindowHeight is > 0 ? App.Services.Settings.WindowHeight : 600,
            MinWindowHeight, 10000);

    /// <summary>
    /// 按 DIP 尺寸换算成物理像素，居中到记住的那块屏；那块屏不在就回落主屏。
    /// ⚠ 缩放比例必须问**目标屏幕**（MonitorCatalog.DpiScaleOf），不能问窗口：本方法在构造函数里跑，
    /// 那时窗口还没落到那块屏上，GetDpiForWindow 返回 96 —— 1000 DIP 被当成 1000 物理像素，
    /// 窗口每次启动缩水 1/scale，缩完的尺寸又被 SaveWindowSize 写回设置，于是越开越小。
    /// </summary>
    private void PlaceCentered(double widthDip, double heightDip)
    {
        var target = MonitorSelection.Resolve(MonitorCatalog.AllScreens(),
            App.Services.Settings.WindowScreen, out string note);
        if (note.Length > 0) Log.Info($"主窗口: {note}");
        var work = target?.WorkArea ?? new PixelRect(0, 0, 1920, 1080);
        double scale = target is { } screen ? MonitorCatalog.DpiScaleOf(screen) : 1.0;
        if (scale <= 0) scale = 1;

        int width = Math.Min((int)(widthDip * scale), work.Width);
        int height = Math.Min((int)(heightDip * scale), work.Height);
        AppWindow.MoveAndResize(new RectInt32(
            work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height));
    }

    /// <summary>窗口中心落在哪块屏；屏幕刚拔掉时返回 null（此时保留旧记录，别写空）。</summary>
    private MonitorScreen? CurrentScreen()
    {
        var pos = AppWindow.Position;
        var size = AppWindow.Size;
        int cx = pos.X + size.Width / 2, cy = pos.Y + size.Height / 2;
        foreach (var s in MonitorCatalog.AllScreens())
            if (cx >= s.Bounds.Left && cx < s.Bounds.Left + s.Bounds.Width
                && cy >= s.Bounds.Top && cy < s.Bounds.Top + s.Bounds.Height)
                return s;
        return null;
    }

    /// <summary>尺寸或位置变化后延迟落盘：拖动会连续触发，直接写会把设置文件刷爆。</summary>
    private void HookSizePersistence()
    {
        _saveSizeTimer = DispatcherQueue.CreateTimer();
        _saveSizeTimer.Interval = TimeSpan.FromMilliseconds(800);
        _saveSizeTimer.IsRepeating = false;
        _saveSizeTimer.Tick += (_, _) => SaveWindowSize();
        AppWindow.Changed += (_, args) =>
        {
            // 只拖到另一块屏、不改尺寸时也要记屏，所以位置变化同样触发
            if (!args.DidSizeChange && !args.DidPositionChange) return;
            _saveSizeTimer.Stop();
            _saveSizeTimer.Start();
        };
    }

    /// <summary>所在屏与尺寸写回设置（尺寸按 DIP）。最大化时尺寸虚高，只记屏不记尺寸。</summary>
    private void SaveWindowSize()
    {
        var settings = App.Services.Settings;
        if (CurrentScreen() is { } screen) settings.WindowScreen = screen.Id;

        double scale = GetDpiForWindow(_hwnd) / 96.0;
        if (!IsZoomed(_hwnd) && scale > 0)
        {
            var size = AppWindow.Size;
            settings.WindowWidth = Math.Max(MinWindowWidth, Math.Round(size.Width / scale));
            settings.WindowHeight = Math.Max(MinWindowHeight, Math.Round(size.Height / scale));
        }
        settings.Save();
    }

    /// <summary>从其它页面跳设置页：走 NavigationView 选中项，左侧高亮才不会和内容对不上。</summary>
    public void ShowSettings()
    {
        foreach (var item in Nav.MenuItems)
        {
            if (item is NavigationViewItem { Tag: "settings" } target)
            {
                Nav.SelectedItem = target;
                return;
            }
        }
    }

    /// <summary>
        /// 按用户设置 + 本机能力应用窗口背景材质（设置页改完也会调这里即时生效）。
        /// 三级回退：Mica（Win11）→ Acrylic（Win10 1809+）→ 纯色分层底。
        /// </summary>
    public void ApplyBackdrop()
    {
        try
        {
            var resolved = WindowBackdrop.Resolve(
                App.Services.Settings.WindowBackdrop,
                WindowBackdrop.IsMicaSupported,
                WindowBackdrop.IsAcrylicSupported);

            var backdrop = WindowBackdrop.Create(resolved);
            SystemBackdrop = backdrop;

            // 关键：有材质时 Root 必须透明，铺任何不透明背景都会把材质整个盖住（包括 Mica）。
            // 纯色模式下才铺一层分层色，让白色卡片能浮起来。
            Root.Background = backdrop == null
                ? (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"]
                : null;
        }
        catch (Exception ex)
        {
            // 背景不该让窗口起不来；出问题就退回纯色，窗口照常可用
            Log.Warn($"应用窗口背景失败，回退纯色: {ex.Message}");
            SystemBackdrop = null;
            try
            {
                Root.Background = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
            }
            catch { /* 连资源都拿不到就保持现状 */ }
        }
    }

        /// <summary>
        /// ExtendsContentIntoTitleBar 之后，右上角系统按钮由 DWM 绘制、颜色不自动跟随主题
        /// （Win10 深色下会变成"黑按钮配深底"，几乎看不见），这里按当前主题显式刷一遍前景色。
        /// </summary>
    private void SyncTitleBarButtonColors()
    {
        try
        {
            var bar = AppWindow.TitleBar;
            var dark = Root.ActualTheme == ElementTheme.Dark;
            var fg = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
            bar.ButtonForegroundColor = fg;
            bar.ButtonHoverForegroundColor = fg;
            bar.ButtonPressedForegroundColor = fg;
            bar.ButtonInactiveForegroundColor = Microsoft.UI.Colors.Gray;
        }
        catch (Exception ex)
        {
            Log.Warn($"同步标题栏按钮配色失败: {ex.Message}");
        }
    }

        /// <summary>
        /// 运行时再设一次窗口图标：非打包 WinUI 3 有时不继承 exe 的 Win32 图标资源，
        /// 任务栏 / Alt-Tab 会显示成空白方块。
        /// ⚠ 本方法在窗口构造期调用，异常必须自己吞掉（构造期抛出会让应用起不来）。
        /// </summary>
    private void ApplyWindowIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "VigilWatt.ico");
            if (File.Exists(path))
            {
                AppWindow.SetIcon(path);
            }
            else
            {
                Log.Warn($"窗口图标文件不存在，跳过 SetIcon: {path}");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"设置窗口图标失败: {ex.Message}");
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is not NavigationViewItem item || item.Tag is not string tag) return;
        var page = tag switch
        {
            "devices" => typeof(DevicesPage),
            "stats" => typeof(StatsPage),
            "history" => typeof(HistoryPage),
            "capture" => typeof(CapturePage),
            "settings" => typeof(SettingsPage),
            "about" => typeof(AboutPage),
            _ => typeof(DevicesPage),
        };
        // 首屏不播转场：缓存页复用后切页才淡入，避免启动时闪一下。
        var transition = _firstNavigation ? null : new EntranceNavigationTransitionInfo();
        _firstNavigation = false;
        ContentFrame.Navigate(page, null, transition);
        // 各页都已 NavigationCacheMode.Required 常驻，BackStack 只剩无界累积的簿记（CR-65）
        ContentFrame.BackStack.Clear();
    }
}
