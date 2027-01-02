using System.Threading;
using Velopack;
using VigilWatt.App.Localization;
using VigilWatt.App.Services;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Localization;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Storage;
using VigilWatt.Core.Utils;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace VigilWatt.App;

/// <summary>应用级服务容器。</summary>
public sealed class AppServices : IDisposable
{
    public SystemTelemetryService Telemetry { get; } = new();
    public AppSettings Settings { get; }
    public HistoryStore History { get; }
    public DeviceManager Manager { get; }
    public DeviceImageService DeviceImages { get; }
    public DeviceIconService DeviceIcons { get; }
    public TrayService Tray { get; private set; } = null!;
    internal IslandController Island { get; private set; } = null!;
    public WidgetWindow? Widget { get; set; }
    public TaskbarPillManager? TaskbarBattery { get; set; }
    public MainWindow? MainWindow { get; set; }

    public AppServices()
    {
        Settings = AppSettings.Load();
        DeviceImages = new DeviceImageService();
        DeviceIcons = new DeviceIconService(Path.Combine(AppPaths.RootDir, "device-icons"));
        DeviceIcons.Sweep(Settings);
        History = new HistoryStore();
        Manager = new DeviceManager(Settings, History);
    }

    public void AttachTray(TrayService tray)
    {
        Tray = tray;
        Island = new(this);
            // 设备状态变化时刷新托盘图标/提示。以前只在启动时渲染一次，而启动那会儿设备还没扫出来，
            // 于是托盘永远显示"暂无在线设备"。两个事件都要订：DeviceUpdated 覆盖电量/在线变化，
            // DevicesChanged 覆盖设备增删。
        Manager.DeviceUpdated += OnDeviceUpdated;
        Manager.DevicesChanged += tray.RequestUpdate;
    }

    private void OnDeviceUpdated(VigilWatt.Core.Models.DeviceStatus _) => Tray.RequestUpdate();

    public void Dispose()
    {
        // 幂等：退出路径（TrayService.Exit）与任何未来的显式释放都可能重复调用
        if (_disposed) return;
        _disposed = true;
        Manager.DeviceUpdated -= OnDeviceUpdated;
        if (Tray != null) Manager.DevicesChanged -= Tray.RequestUpdate;
        try { Island?.Dispose(); } catch (Exception ex) { Log.Warn($"灵动岛退出失败：{ex.Message}"); }
        // 逐个兜底：释放 HID 句柄 / Timer / SQLite 连接。任一项失败不能连累其余（CR-07）。
        try { Telemetry.Dispose(); } catch (Exception ex) { Log.Warn(ex.Message); }
        try { DeviceImages.Dispose(); } catch (Exception ex) { Log.Warn($"DeviceImageService 释放失败: {ex.Message}"); }
        try { Views.CapturePage.DisposeActive(); } catch (Exception ex) { Log.Warn($"采集会话释放失败: {ex.Message}"); }
        try { Manager.Dispose(); } catch (Exception ex) { Log.Warn($"DeviceManager 释放失败: {ex.Message}"); }
        try { History.Dispose(); } catch (Exception ex) { Log.Warn($"HistoryStore 释放失败: {ex.Message}"); }
    }

    private bool _disposed;
}

/// <summary>
/// 功 能： 应用入口：单实例、全局异常熔断，并拉起主窗口。
/// 2026/10/06 15:53:36 xliu
/// </summary>
public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    private static string _updateStatusMessage = UiText.Get("S_213f55e5e5", UiText.Get("S_213f55e5e5", "启动时检查更新"));
    public static event Action<string>? UpdateStatusChanged;
    public static string UpdateStatusMessage
    {
        get => _updateStatusMessage;
        internal set
        {
            _updateStatusMessage = value;
            UpdateStatusChanged?.Invoke(value);
        }
    }
    private static Mutex? _singleInstanceMutex;

    /// <summary>全局异常熔断：窗口内累计次数（见构造里的 UnhandledException）。</summary>
    private static int _unhandledBurst;
    private static DateTimeOffset _lastUnhandledAt;
    /// <summary>熔断统计窗口：距上次异常超过它就重新计数（"连续"= 短时间内密集发生）。</summary>
    private static readonly TimeSpan UnhandledBurstWindow = TimeSpan.FromMinutes(1);

    /// <summary>窗口内未处理异常达到这个数就停止吞异常。</summary>
    private const int UnhandledBurstLimit = 5;

    public App()
    {
        InitializeComponent();
        // 文案表单例：XAML 页面通过 DataContext 绑定它，C# 通过 Strings.Current 取文案
        _ = new Strings();

        // 全局异常兜底：写日志便于排错。
        // 熔断（CR-08）：以前一律 e.Handled=true 无限吞掉，应用会"看起来在跑、实际什么都没做"。
        // 短窗口内连续多次未处理异常说明状态已不可信，此时不再吞、交给进程按崩溃路径退出（日志已留痕）。
        UnhandledException += (s, e) =>
        {
            var now = DateTimeOffset.Now;
            if (now - _lastUnhandledAt > UnhandledBurstWindow) _unhandledBurst = 0;
            _lastUnhandledAt = now;
            _unhandledBurst++;

            Log.Error($"XAML 未处理异常（{UnhandledBurstWindow.TotalSeconds:0}s 内第 {_unhandledBurst} 次）", e.Exception);
            if (_unhandledBurst < UnhandledBurstLimit)
            {
                e.Handled = true;
            }
            else
            {
                Log.Error($"未处理异常已达 {UnhandledBurstLimit} 次，不再吞掉，交给进程退出");
                e.Handled = false;
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            Log.Error("未处理异常", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Log.Error("未观察的 Task 异常", e.Exception);
            e.SetObserved();
        };

        // 退出兜底：任何退出路径（含非托盘路径、Environment.Exit）都会触发 ProcessExit，
        // 保证单实例互斥量被释放、日志被刷盘。与 TrayService.Exit 里的显式调用互为保险。
        AppDomain.CurrentDomain.ProcessExit += (s, e) => ShutdownLogging();
    }

    /// <summary>托盘退出已调用 AppServices.Dispose。其他退出路径在释放互斥量前补刷流量。</summary>
    internal static void ShutdownLogging()
    {
        try { Services?.Telemetry.FinishRecording(); }
        catch (Exception ex) { Log.Warn($"退出时流量保存失败: {ex.Message}"); }
        var mutex = Interlocked.Exchange(ref _singleInstanceMutex, null);
        if (mutex != null)
        {
            try { mutex.ReleaseMutex(); } catch { /* 非持有线程调用会抛，忽略 */ }
            try { mutex.Dispose(); } catch { /* 忽略 */ }
        }
        Log.Shutdown();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 单实例：重复启动直接退出
        _singleInstanceMutex = new Mutex(true, "VigilWatt_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Log.Info("检测到已有实例运行，退出");
            ShutdownLogging();
            Environment.Exit(0);
            return;
        }

        // 启动兜底：任何一步抛异常都会让进程静默死亡（XAML 包成 stowed exception，
        // 事件日志只留 Microsoft.UI.Xaml.dll / 0xc000027b，应用日志一行没有），
        // 用户只看到"点了没反应"。这里把真实异常落到日志并弹窗，再退出。
        try
        {
            StartCore(args);
        }
        catch (Exception ex)
        {
            StartupGuard.Fatal(Strings.Current.Get("S_44542b2183"), ex);
            ShutdownLogging();
            Environment.Exit(1);
        }
    }

    /// <summary>真正的启动流程。由 <see cref="OnLaunched"/> 的兜底包住，本身不做异常处理。</summary>
    private void StartCore(LaunchActivatedEventArgs args)
    {
        // 日志写不进去时 Emit 会静默丢弃所有行，用户那边看到的就是"一行日志都没有"，
        // 进而没法判断到底卡在哪。先探一次，不行就明说，别让人对着一个哑巴应用猜。
        if (!Log.TryProbeWriter(out var logError))
        {
            StartupGuard.Warn(Strings.Current.Get("S_c23ebb5b7a"),
                Strings.Current.Format("S_29812524d6", logError) +
                Strings.Current.Get("S_0e18b858ed") +
                Strings.Current.Get("S_5b85f3f010"));
        }

        Services = new AppServices();
        // 语言必须在任何窗口/托盘/贴片创建前定下来：XAML 绑定取的就是 Strings.Current 这张表
        Strings.Current.Initialize(Services.Settings.Language);
        // 日志级别与按日保留天数：启动时应用（重启生效，不追求热更新）
        Log.MinLevel = LogLevelNames.Parse(Services.Settings.LogLevel);
        Log.RetentionDays = Services.Settings.LogRetentionDays;

        Log.Info($"启动 VigilWatt，参数: {args.Arguments}");
        Log.Info("进程身份: " + ProcessIdentity.Describe());


        Services.MainWindow = new MainWindow();

        Services.AttachTray(new TrayService(Services));
        Services.Tray.Initialize();
        Services.Manager.Start();

        // 没有可用托盘入口时必须显示主窗口，否则用户连退出菜单也打不开。
        if (!Services.Settings.StartMinimized || !Services.Tray.HasIcon)
        {
            Services.MainWindow.EnsureContent();
            Services.MainWindow.Activate();
        }

        if (Services.Settings.WidgetEnabled)
        {
            Services.Widget = new WidgetWindow();
            Services.Widget.Activate();
        }

        Services.Telemetry.Apply();
        if (Services.Settings.ShowTaskbarPill)
        {
            Services.TaskbarBattery = new TaskbarPillManager();
        }

        Services.Island.Apply();
        // 自绘界面不走 XAML 绑定：语言切换后按各自的重绘入口刷新
        Strings.LanguageChanged += () =>
        {
            Services.Tray.RequestUpdate();
            Services.TaskbarBattery?.RefreshFromSettings();
            Services.Widget?.RefreshForLanguage();
            Services.Island.RefreshForLanguage();
        };
        _ = Services.Island.Updates.CheckAsync(false);
    }
}
