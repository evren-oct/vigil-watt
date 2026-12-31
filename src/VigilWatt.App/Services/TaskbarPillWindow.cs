using VigilWatt.Core.Settings;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using VigilWatt.Core.Models;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Utils;
using Gdi = System.Drawing;
using GdiImaging = System.Drawing.Imaging;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 任务栏电量贴片：**真嵌进任务栏**——一个原生分层窗口，<c>SetParent</c> 挂成任务栏 （<c>Shell_TrayWnd</c>）的子窗口，内容用 <c>UpdateLayeredWindow</c> 提交 32 位 ARGB 位图。
/// 2026/10/12 17:20:14 xliu
/// 三道锁（SetParent / WS_EX_LAYERED / UpdateLayeredWindow）见 docs/dev/runtime-pitfalls.md §16。
/// </summary>
public sealed class TaskbarPillWindow : IDisposable
{
    private const string ClassName = "VigilWattTaskbarPill";
    private const string TipClassName = "VigilWattTaskbarPillTip";
    private const string WindowTitle = "VigilWatt 任务栏电量";
    private const int FollowIntervalMs = 1000;

    /// <summary>拖动轮询节拍；手停住时退到 <see cref="DragIdleTickMs"/>，见 docs/dev/runtime-pitfalls.md §16.5。</summary>
    private const int DragTickMs = 16;
    private const int DragIdleTickMs = 100;
    private const int DragIdleTicks = 3;

    /// <summary>第三方窗口扫描节流：几何变了立即扫，否则最多 3 秒扫一次。</summary>
    private const int OccupiedScanIntervalMs = 3000;

    private const double MinHeightDip = 22, MaxHeightDip = 40;
    private const double TaskbarMarginDip = 6;
    private const double EdgeGapDip = 6;
    private const double TipGapDip = 4;

    /// <summary>系统拖动阈值读不到时的兜底（DIP）：4 与 Windows 默认 SM_CXDRAG 一致。</summary>
    private const double DragThresholdFallbackDip = 4;

    /// <summary>交给非托管代码的回调必须静态压住，否则被 GC 回收后窗口再来消息就是访问已释放内存。</summary>
    private static readonly Native.WndProcDele StaticProc = WndProc;
    private static readonly Native.WndProcDele TipProc = TipWndProc;
    private static readonly Native.EnumChildProc OccupiedProc = CollectOccupied;

    private static bool _classRegistered;
    private static bool _tipClassRegistered;

    /// <summary>同一时刻只允许一个贴片；窗口过程是静态的，靠它转回实例。</summary>
    private static TaskbarPillWindow? _current;

    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;
    private readonly DispatcherQueueTimer _dragTimer;

    private IntPtr _hwnd, _taskbar, _tipHwnd;
    private IntPtr _trayHwnd;
    private IntPtr _memDc, _dib, _oldDib, _dibBits;
    private IntPtr _tipMemDc, _tipDib, _tipOldDib, _tipDibBits;
    private int _dibW, _dibH;
    private int _tipDibW, _tipDibH;
    private Gdi.Bitmap? _bitmap;
    private int _pillW, _pillH;
    private int _rowHeight, _budget, _verticalWidth;
    private bool _noRoom;
    private Task<PixelRect[]>? _buttonScan;
    private PixelRect[] _buttons = [];

    /// <summary>上次渲染用的缩放。缩放变了即使高度没变也要重画（字宽、圆角都按缩放算）。</summary>
    private float _renderScale;
    private int _offsetPx;
    private int _offsetDpi;
    private uint _windowDpi;
    private bool _dragging;
    private int _dragStartCursor, _dragStartOffset;
    private int _dragIdleTicks, _pollX, _pollY;
    private bool _btnWasDown;   // 上轮询左键状态，用于检测按下边缘
    private bool _locked;       // 位置锁定：锁定时不响应拖动，轮询也停掉
    private bool _taskbarHorizontal = true;
    private bool _wasHidden;
    private PixelRect _taskbarRect, _trayRect;
    private IReadOnlyList<PixelRect> _occupied = Array.Empty<PixelRect>();
    private bool _occupiedScanned;
    private long _lastOccupiedScanTicks;
    /// <summary>上次真正提交的位图/位置；相同就跳过 CopyToDib + UpdateLayeredWindow。</summary>
    private (int X, int Y, int W, int H, int Version)? _lastUpload;
    private int _renderVersion;
    private int _refreshQueued;
    private int _rebuildQueued;
    private bool _needRender = true;
    private bool _disposed;
    private IReadOnlyList<TaskbarPillRenderer.HitChip> _hits = Array.Empty<TaskbarPillRenderer.HitChip>();
    private string? _hoverId;
    private string? _shownTipId;
    private bool _tipVisible;
    private bool _hoverArmed;
    private readonly Action? _onInvalidate;
    private readonly DispatcherQueueHandler _refreshHandler;
    private readonly DispatcherQueueHandler _rebuildHandler;

    /// <summary>窗口仍有效（未销毁）。供协调层快速路径判断。</summary>
    public bool IsWindowValid => _hwnd != IntPtr.Zero && Native.IsWindow(_hwnd);

    public TaskbarPillWindow(IntPtr taskbarHwnd, Action? onInvalidate = null)
    {
        // 进程内只允许一个贴片窗口：上一实例还在就先收掉，否则它的窗口没人驱动、会冻在屏幕上
        _current?.Dispose();
        _current = this;
        _taskbar = taskbarHwnd;
        _onInvalidate = onInvalidate;
        _refreshHandler = RefreshNow;
        _rebuildHandler = RebuildNow;
        LoadOffsetFromSettings();

        // 拖动轮询表（10Hz，锁定时不启动）：Win11 任务栏 XAML 输入管理器会吃掉子窗口的鼠标消息，
        // 不能靠 WM_LBUTTONDOWN 启动拖动，只能轮询检测（runtime-pitfalls.md §16.5.1）。
        _dragTimer = _dispatcher.CreateTimer();
        _dragTimer.Interval = TimeSpan.FromMilliseconds(DragIdleTickMs);
        _dragTimer.Tick += (_, _) => OnDragTick();
        _locked = App.Services.Settings.TaskbarBatteryLockPosition;
        SyncDragTimer();

        EnsureWindow();

        // 可反复开/关（设置页每次保存都可能 Dispose 后置 null），订阅必须用命名方法并在 Dispose 里解绑
        App.Services.Telemetry.PillChanged += RequestRefresh;
        App.Services.Manager.DeviceUpdated += OnDeviceUpdated;
        App.Services.Manager.DevicesChanged += OnDevicesChanged;

        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(FollowIntervalMs);
        _timer.Tick += (_, _) => Update();
        _timer.Start();

        Update();
    }

    private void LoadOffsetFromSettings()
    {
        var s = App.Services.Settings;
        _offsetPx = s.TaskbarBatteryOffsetX;
        _offsetDpi = s.TaskbarBatteryOffsetDpi;
    }

    private void OnDeviceUpdated(DeviceStatus _) => InvalidateDevices();

    private void OnDevicesChanged() => InvalidateDevices();

    /// <summary>合并刷新请求：一轮轮询会对 N 台设备各发一次事件，逐个排队就是 N 次全量重建。</summary>
    private void InvalidateDevices()
    {
        Interlocked.Increment(ref _revision);
        RequestRefresh();
    }

    private void RequestRefresh()
    {
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        if (!_dispatcher.TryEnqueue(_refreshHandler))
            Interlocked.Exchange(ref _refreshQueued, 0);
    }

    private void RefreshNow()
    {
        Interlocked.Exchange(ref _refreshQueued, 0);
        _needRender = true;
        Update();
    }

    /// <summary>设置保存后的即时生效入口（开关/显示内容/最多台数可能都变了）。</summary>
    public void RefreshFromSettings()
    {
        _estimates = null;
        LoadOffsetFromSettings();
        _locked = App.Services.Settings.TaskbarBatteryLockPosition;
        SyncDragTimer();
        _needRender = true;
        Update();
    }

    /// <summary>应用锁定状态：锁定时停掉拖动轮询（常驻 10Hz 读全局按键只为支持拖动）。</summary>
    public void SetLockPosition(bool locked)
    {
        _locked = locked;
        SyncDragTimer();
    }

    /// <summary>按锁定状态启停拖动轮询；正在拖的立刻收尾，避免锁定瞬间留下半截偏移。</summary>
    private void SyncDragTimer()
    {
        if (_locked)
        {
            EndDrag();
            _btnWasDown = false;
            _dragTimer.Stop();
            return;
        }
        if (_disposed) return;
        _dragTimer.Interval = TimeSpan.FromMilliseconds(DragIdleTickMs);
        _dragTimer.Start();
    }

    /// <summary>重置到默认位置：offset=0，按当前 DPI 绑定。</summary>
    public void ResetPosition()
    {
        uint dpi = TaskbarDpi();
        if (dpi == 0) dpi = 96;
        if (!App.Services.Settings.TryPatch(s =>
        {
            s.TaskbarBatteryOffsetX = 0;
            s.TaskbarBatteryOffsetDpi = (int)dpi;
        })) return;
        LoadOffsetFromSettings();
        _dragStartOffset = 0;
        EndDrag();
        _needRender = true;
        Update();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _timer.Stop();
            _dragTimer.Stop();
            EndDrag();
            App.Services.Telemetry.PillChanged -= RequestRefresh;
            App.Services.Manager.DeviceUpdated -= OnDeviceUpdated;
            App.Services.Manager.DevicesChanged -= OnDevicesChanged;
            HideTip();
        }
        catch (Exception ex)
        {
            Log.Warn($"任务栏贴片：释放前置步骤失败: {ex.Message}");
        }
        finally
        {
            // 窗口销毁必须在 finally：上面任一步抛异常都不能把窗口留在屏幕上（它会变成没人驱动的残留）
            ReleaseWindow();
            _taskbar = IntPtr.Zero;
            if (ReferenceEquals(_current, this)) _current = null;
        }
    }

    // ---------- 窗口 ----------

    private static void RegisterClassOnce()
    {
        if (_classRegistered) return;
        _classRegistered = true;

        var wc = new Native.WNDCLASSW
        {
            style = Native.CS_DBLCLKS,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticProc),
            hInstance = Native.GetModuleHandleW(null),
            hCursor = Native.LoadCursorW(IntPtr.Zero, (IntPtr)Native.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = ClassName,
        };
        Native.RegisterClassW(ref wc);
    }

    /// <summary>建窗口并挂进任务栏。窗口被父窗口带走（Explorer 重启）后由调用方重新调它。</summary>
    private void EnsureWindow()
    {
        if (_hwnd != IntPtr.Zero && Native.IsWindow(_hwnd)) return;
        ReleaseWindow();

        RegisterClassOnce();
        var hInstance = Native.GetModuleHandleW(null);
        _hwnd = Native.CreateWindowExW(
            (uint)(Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE),
            ClassName, WindowTitle, Native.WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            Log.Warn($"任务栏贴片：窗口创建失败，err={Marshal.GetLastWin32Error()}");
            return;
        }

        AttachToTaskbar();
        SweepOrphanWindows();
        EnsureTipWindow();
        _windowDpi = TaskbarDpi();
        Native.ShowWindow(_hwnd, Native.SW_SHOWNOACTIVATE);
        Log.Debug($"任务栏贴片：建窗 0x{_hwnd.ToInt64():X}，任务栏 0x{_taskbar.ToInt64():X}");
    }

    /// <summary>清掉本进程留在同一任务栏上的其它贴片窗口：重建风暴里漏销毁的那个没人驱动，会冻在旧位置。</summary>
    private void SweepOrphanWindows()
    {
        if (_taskbar == IntPtr.Zero || _hwnd == IntPtr.Zero) return;

        uint self = (uint)Environment.ProcessId;
        var child = Native.FindWindowExW(_taskbar, IntPtr.Zero, ClassName, null);
        while (child != IntPtr.Zero)
        {
            var next = Native.FindWindowExW(_taskbar, child, ClassName, null);
            // 只扫本进程：Debug 版与安装版同时跑时，不能把对方正在用的贴片杀掉
            if (child != _hwnd && Native.ProcessIdOf(child) == self)
            {
                Log.Warn($"任务栏贴片：清掉残留窗口 0x{child.ToInt64():X}");
                Native.ShowWindow(child, Native.SW_HIDE);
                Native.DestroyWindow(child);
            }
            child = next;
        }
    }

    private static void RegisterTipClassOnce()
    {
        if (_tipClassRegistered) return;
        _tipClassRegistered = true;
        var wc = new Native.WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(TipProc),
            hInstance = Native.GetModuleHandleW(null),
            hCursor = Native.LoadCursorW(IntPtr.Zero, (IntPtr)Native.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = TipClassName,
        };
        Native.RegisterClassW(ref wc);
    }

    /// <summary>自绘置顶分层提示：不挂任务栏、不用 TOOLTIPS_CLASS（§16.10）。</summary>
    private void EnsureTipWindow()
    {
        if (_tipHwnd != IntPtr.Zero && Native.IsWindow(_tipHwnd)) return;
        ReleaseTipWindow();
        RegisterTipClassOnce();

        var hInstance = Native.GetModuleHandleW(null);
        _tipHwnd = Native.CreateWindowExW(
            (uint)(Native.WS_EX_LAYERED | Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE),
            TipClassName, "", Native.WS_POPUP,
            0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_tipHwnd == IntPtr.Zero)
            Log.Warn($"任务栏贴片：提示窗创建失败，err={Marshal.GetLastWin32Error()}");
    }

    private void ReleaseTipWindow()
    {
        HideTip();
        ReleaseTipDib();
        if (_tipHwnd != IntPtr.Zero)
        {
            DestroyWindowChecked(_tipHwnd);
            _tipHwnd = IntPtr.Zero;
        }
    }

    private static IntPtr TipWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        Native.DefWindowProcW(hwnd, msg, wParam, lParam);

    /// <summary>
    /// 挂成任务栏的子窗口。**SetParent 不会自动改 WS_CHILD/WS_POPUP**（MSDN 明确要求自己同步），
    /// 不同步的话坐标仍按桌面算、裁剪也不对。
    /// </summary>
    private void AttachToTaskbar()
    {
        if (_taskbar == IntPtr.Zero || _hwnd == IntPtr.Zero) return;

        Native.SetParent(_hwnd, _taskbar);
        var style = Native.GetWindowLongPtr(_hwnd, Native.GWL_STYLE).ToInt64();
        style = (style & ~(long)Native.WS_POPUP) | (long)Native.WS_CHILD;
        Native.SetWindowLongPtr(_hwnd, Native.GWL_STYLE, new IntPtr(style));
    }

    /// <summary>DPI/显示配置变了要 Destroy+重建；不能在 WndProc 里 DestroyWindow（§16.8）。</summary>
    private void RequestRebuild()
    {
        if (Interlocked.Exchange(ref _rebuildQueued, 1) == 1) return;
        if (!_dispatcher.TryEnqueue(_rebuildHandler))
            Interlocked.Exchange(ref _rebuildQueued, 0);
    }

    private void RebuildNow()
    {
        Interlocked.Exchange(ref _rebuildQueued, 0);
        if (_disposed) return;
        if (_onInvalidate != null)
        {
            _onInvalidate();
            return;
        }
        EndDrag();
        ReleaseWindow();
        _taskbarRect = default;
        _trayRect = default;
        EnsureWindow();
        _needRender = true;
        Update();
    }

    private void ReleaseWindow()
    {
        EndDrag();
        ReleaseTipWindow();
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindowChecked(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        _windowDpi = 0;
        _wasHidden = false;
        _trayHwnd = IntPtr.Zero;
        ReleaseDib();
        _bitmap?.Dispose();
        _bitmap = null;
        _pillW = _pillH = 0;
        _occupied = Array.Empty<PixelRect>();
        _occupiedScanned = false;
        _lastOccupiedScanTicks = 0;
        _lastUpload = null;
        _hits = Array.Empty<TaskbarPillRenderer.HitChip>();
        _hoverId = null;
        _hoverArmed = false;
        _needRender = true;
    }

    /// <summary>销毁失败不能当成功：句柄照样清零后窗口就没人管了，只会冻在屏幕上（贴片"多一个"的成因之一）。</summary>
    private static void DestroyWindowChecked(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd)) return;
        if (Native.DestroyWindow(hwnd)) return;

        int err = Marshal.GetLastWin32Error();
        Log.Warn($"任务栏贴片：窗口销毁失败 0x{hwnd.ToInt64():X}，err={err}，改为隐藏后重试");
        Native.ShowWindow(hwnd, Native.SW_HIDE);
        Native.DestroyWindow(hwnd);
    }

    // ---------- 更新 ----------

    private void Update()
    {
        if (_disposed) return;
        // 本方法经 DispatcherQueue 回调调用，回调里未捕获的异常会绕过 Application.UnhandledException
        // 直接 fail-fast，必须整体兜底
        try
        {
            UpdateCore();
        }
        catch (Exception ex)
        {
            Log.Warn($"任务栏贴片更新失败: {ex.Message}");
        }
    }

    private void UpdateCore()
    {
        EnsureWindow();
        if (_hwnd == IntPtr.Zero) return;

        // 协调层传入的任务栏已失效：通知上层重建，自己不再尝试找新任务栏
        if (_taskbar == IntPtr.Zero || !Native.IsWindow(_taskbar))
        {
            _onInvalidate?.Invoke();
            return;
        }

        // Explorer 重启或父窗口被拆：重新挂
        if (Native.GetParent(_hwnd) != _taskbar)
            AttachToTaskbar();

        // 任务栏 DPI 变了：分层子窗口坐标空间跟创建时绑死，只重算矩形不够
        uint dpi = TaskbarDpi();
        if (dpi == 0) return;   // 句柄正在重建：这一拍别按 100% 算尺寸，等下一拍
        if (_windowDpi == 0) _windowDpi = dpi;   // 建窗时没读到 DPI：以当前为基准，否则之后的变化永远检测不到
        if (dpi != _windowDpi)
        {
            _onInvalidate?.Invoke();
            return;
        }

        if (!TryGetTaskbar(out var rect, out var tray, out var occupied, out bool hidden)) return;
        // 任务栏自动隐藏时只剩约 2px 厚的边：子窗口会自己跟着父窗口走，别按 2px 重算尺寸位置
        if (hidden)
        {
            _wasHidden = true;
            HideForSpace();
            return;
        }
        else if (_wasHidden)
        {
            // 自动隐藏回来后强制重传一次：极少数 DWM 场景会把隐藏期间的分层面丢掉
            _wasHidden = false;
            _lastUpload = null;
        }

        if (rect != _taskbarRect || tray != _trayRect)
        {
            _taskbarRect = rect;
            _trayRect = tray;
            _taskbarHorizontal = TaskbarLayout.IsHorizontal(rect);
        }
        // 托盘也作为硬占用传给拖动定位，不允许拖进时钟区域。
        _occupied = occupied;

        // 尺寸每拍按当前矩形与当前缩放重算，不能只在"矩形变了"时算：换线（Type-C / 扩展坞）后
        // 缩放会变而任务栏像素尺寸可能不变，那时贴片会一直用旧尺寸。
        float scale = dpi / 96f;
        var preferences = App.Services.Settings;
        double margin = preferences.PillLayout == 1 || preferences.PillStyle.Advanced ||
            preferences.PillStyle.Size > 16 || preferences.ActiveMetrics != 0 ? 0 : TaskbarMarginDip;
        int height = Math.Min(rect.Height, TaskbarLayout.PillHeight(rect, scale, margin, MinHeightDip, MaxHeightDip));
        int gap = (int)Math.Round(EdgeGapDip * scale);
        int free = TaskbarLayout.FreeLength(rect, occupied, gap);
        int budget = Math.Min(free, (int)Math.Round(preferences.PillStyle.MaxWidth * scale));
        int vertical = _taskbarHorizontal ? 0 : rect.Width;
        if (height != _rowHeight || scale != _renderScale || budget != _budget || vertical != _verticalWidth)
        {
            _rowHeight = height;
            _renderScale = scale;
            _budget = budget;
            _verticalWidth = vertical;
            _needRender = true;
        }
        if (budget <= 0) { HideForSpace(); return; }
        if (_needRender || _bitmap == null) Render();
        if (_pillW <= 0) { HideForSpace(); return; }
        ApplyPosition();
        if (_noRoom)
        {
            Native.ShowWindow(_hwnd, Native.SW_SHOWNOACTIVATE);
            _noRoom = false;
        }
    }

    private void HideForSpace()
    {
        if (_noRoom) return;
        _noRoom = true;
        OnMouseLeave();
        _lastUpload = null;
        Native.ShowWindow(_hwnd, Native.SW_HIDE);
    }

    /// <summary>读当前任务栏、托盘与第三方窗口矩形（物理像素、屏幕坐标）；<paramref name="hidden"/> 表示自动隐藏已收起。</summary>
    private bool TryGetTaskbar(
        out PixelRect taskbar, out PixelRect tray, out IReadOnlyList<PixelRect> occupied, out bool hidden)
    {
        taskbar = default;
        tray = default;
        occupied = Array.Empty<PixelRect>();
        hidden = false;

        if (_taskbar == IntPtr.Zero || !Native.GetWindowRect(_taskbar, out var rect)) return false;

        taskbar = new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height);
        if (TaskbarLayout.IsTaskbarHidden(taskbar))
        {
            hidden = true;
            return true;
        }

        // 托盘找不到不算失败：退回用任务栏自身边缘定位，贴片照样显示。句柄缓存，别每秒 FindWindowEx。
        if (_trayHwnd == IntPtr.Zero || !Native.IsWindow(_trayHwnd))
            _trayHwnd = Native.FindWindowExW(_taskbar, IntPtr.Zero, Native.TrayNotifyClassName, null);
        if (_trayHwnd != IntPtr.Zero && Native.GetWindowRect(_trayHwnd, out var trayRect))
            tray = new PixelRect(trayRect.Left, trayRect.Top, trayRect.Width, trayRect.Height);

        // 任务栏几何没变时，第三方窗口不必每秒扫：3 秒一次足够，新工具出现最多晚 3 秒。
        bool geometryChanged = taskbar != _taskbarRect || tray != _trayRect;
        long now = Environment.TickCount64;
        bool due = now - _lastOccupiedScanTicks >= OccupiedScanIntervalMs;
        if (!_occupiedScanned || geometryChanged || due)
        {
            if (geometryChanged) _buttons = [];
            if (_buttonScan is { IsCompletedSuccessfully: true } && !geometryChanged)
                _buttons = _buttonScan.Result;
            if (_buttonScan == null || _buttonScan.IsCompleted)
            {
                var handle = _taskbar;
                var area = taskbar;
                _buttonScan = Task.Run(() => TaskbarButtons.Read(handle, area));
            }
            var blocks = GetOccupiedRects(_taskbar, taskbar).Concat(_buttons).ToList();
            if (tray.Width > 0 && tray.Height > 0) blocks.Add(tray);
            occupied = blocks;
            _occupiedScanned = true;
            _lastOccupiedScanTicks = now;
        }
        else
        {
            occupied = _occupied;
        }
        return true;
    }

    /// <summary>任务栏上其它进程的可见窗口：贴片默认位要避开它们，否则会盖住 TrafficMonitor 之类。</summary>
    private static IReadOnlyList<PixelRect> GetOccupiedRects(IntPtr taskbarHwnd, PixelRect taskbar)
    {
        if (taskbarHwnd == IntPtr.Zero) return Array.Empty<PixelRect>();

        var context = new OccupiedContext(
            new List<PixelRect>(), taskbar,
            Native.ProcessIdOf(taskbarHwnd), (uint)Environment.ProcessId);
        var handle = GCHandle.Alloc(context);
        try
        {
            Native.EnumChildWindows(taskbarHwnd, OccupiedProc, GCHandle.ToIntPtr(handle));
            return context.Rects;
        }
        finally
        {
            handle.Free();
        }
    }

    private sealed record OccupiedContext(List<PixelRect> Rects, PixelRect Taskbar, uint ShellPid, uint SelfPid);

    private static bool CollectOccupied(IntPtr hwnd, IntPtr lParam)
    {
        var context = (OccupiedContext)GCHandle.FromIntPtr(lParam).Target!;
        if (!Native.IsWindowVisible(hwnd)) return true;

        uint pid = Native.ProcessIdOf(hwnd);
        if (pid == context.SelfPid) return true;
        if (pid == context.ShellPid && Native.ClassNameOf(hwnd) is not
            ("Start" or "SearchButton" or "TaskViewButton" or "TrayClockWClass" or "ClockButton")) return true;
        if (Native.ClassNameOf(hwnd) == ClassName) return true;

        if (!Native.GetWindowRect(hwnd, out var rect)) return true;
        var occupied = new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height);
        if (occupied.Width <= 0 || occupied.Height <= 0) return true;
        if (occupied.Right <= context.Taskbar.Left || occupied.Left >= context.Taskbar.Right ||
            occupied.Bottom <= context.Taskbar.Top || occupied.Top >= context.Taskbar.Bottom) return true;

        context.Rects.Add(occupied);
        return true;
    }

    private Dictionary<string, RemainingTimeEstimateResult>? _estimates;
    private int _revision;
    private int _cachedRevision = -1;

    private void Render()
    {
        var devices = SelectDevices(out var overflowNames);
        int revision = Volatile.Read(ref _revision);
        if (_estimates == null || _cachedRevision != revision || _estimates.Count != devices.Count ||
            devices.Any(d => !_estimates.ContainsKey(d.Id)))
        {
            _estimates = devices.ToDictionary(d => d.Id, d => App.Services.Manager.GetRemainingTimeEstimate(d));
            _cachedRevision = revision;
        }
        var bmp = RenderSnapshot(devices, overflowNames, _estimates, _rowHeight, Scale, _budget,
            _verticalWidth, out int width, out var hits);

        _bitmap?.Dispose();
        _bitmap = bmp;
        _pillW = width;
        _pillH = bmp.Height;
        _hits = hits;
        _renderVersion++;
        _needRender = false;

        // 电量刷新很勤：同一台仍在鼠标下则只重摆位置，不重新计悬停
        if (_tipVisible && _shownTipId != null)
            RepositionTipIfStillHovering();
    }

    internal static Gdi.Bitmap RenderSnapshot(IReadOnlyList<DeviceStatus> devices, IReadOnlyList<string> overflow,
        IReadOnlyDictionary<string, RemainingTimeEstimateResult>? estimates, int height, float scale, int budget,
        int vertical, out int width, out IReadOnlyList<TaskbarPillRenderer.HitChip> hits)
    {
        var settings = App.Services.Settings;
        var icons = devices.ToDictionary(d => d.Id, d => DevicePresentation.ResolveIcon(d, settings));
        var skin = TaskbarPillRenderer.SkinFor(IsLightTheme());
        if (new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
        {
            var color = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Foreground);
            skin = skin with { Text = Gdi.Color.FromArgb(color.R, color.G, color.B) };
        }
        else if (settings.PillTextColor is 1 or 2)
            skin = skin with { Text = TaskbarPillRenderer.SkinFor(settings.PillTextColor == 2).Text };
        return TaskbarPillRenderer.Render(devices, overflow, icons, estimates, skin, height, scale,
            out width, out hits, App.Services.Telemetry.PillColumns(!settings.PillStyle.Advanced && settings.PillLayout == 3).SelectMany(c => c).ToArray(),
            budget, settings.PillLayout, settings.PillStyle, vertical);
    }

    /// <summary>
    /// 取要显示的设备。**本机电量恒定排除**：Windows 任务栏自己已经有一个电池图标，
    /// 再在贴片上重复一遍只是噪音（与托盘"最低电量"不统计本机是同一个理由）。
    /// </summary>
    internal static List<DeviceStatus> SelectDevices(out IReadOnlyList<string> overflowNames)
    {
        overflowNames = Array.Empty<string>();
        if (!App.Services.Settings.TaskbarBatteryEnabled) return [];
        var settings = App.Services.Settings;
        var selection = TaskbarSelection.Read(settings);
        var all = App.Services.Manager.TaskbarDevices(out var folded)
            .Where(d => d.IsOnline && d.Source != DeviceSource.System)
            .Where(d => selection.IsAll ||
                (folded.TryGetValue(d.Id, out var other) && selection.DeviceIds.Contains(other)) ||
                selection.Selected(d.Id,
                DeviceCustomizationResolver.DisplayName(d.Id, d.DisplayName, settings.DeviceCustomizations)))
            .Select(d => DevicePresentation.Apply(d, App.Services.Settings))
            .OrderBy(d => DeviceStatusFormatter.IsChargingOrFull(d.Charging))
            .ThenBy(d => d.BatteryPercent ?? 999)
            .ThenBy(d => d.DisplayName)
            .ToList();

        if (TaskbarBatteryMode.Normalize(App.Services.Settings.TaskbarBatteryMode) == TaskbarBatteryMode.Lowest)
            return all.Count > 0 ? [all[0]] : [];

        int max = TaskbarBatteryOptions.Clamp(App.Services.Settings.TaskbarBatteryMaxDevices);
        if (all.Count <= max) return all;
        overflowNames = all.Skip(max).Select(d => $"{d.DisplayName} {DeviceStatusFormatter.PercentText(d.BatteryPercent, "—")}").ToList();
        return all.GetRange(0, max);
    }

    private void ApplyPosition()
    {
        if (_bitmap == null || _pillW == 0 || _pillH == 0) return;

        int gap = (int)Math.Round(EdgeGapDip * Scale);
        int placeOffset = OffsetForCurrentDpi(out _);
        var (x, y) = TaskbarLayout.Place(
            _taskbarRect, _trayRect, _pillW, _pillH, placeOffset, gap, _occupied, out int applied);
        // 过渡帧（拔插显示器时任务栏/托盘矩形短暂错位）也会夹紧；只有拖动中才把夹紧结果写回记忆，
        // 否则分辨率往返后用户偏移会被污染。反推写回语义见 docs/dev/runtime-pitfalls.md §16.5。
        if (_dragging) _offsetPx = applied;

        // 子窗口的坐标是**相对父窗口客户区**的，定位数学算出来的是屏幕坐标，这里换算一次
        var pt = new Native.POINT { X = x, Y = y };
        Native.ScreenToClient(_taskbar, ref pt);
        // 位置/尺寸/位图都没变就不提交：UpdateLayeredWindow 要整张拷一遍，每秒一次纯属浪费。
        if (_lastUpload is { } last &&
            last.X == pt.X && last.Y == pt.Y &&
            last.W == _pillW && last.H == _pillH &&
            last.Version == _renderVersion)
            return;
        Upload(pt.X, pt.Y);
    }

    /// <summary>把记下的偏移换算成当前任务栏 DPI 下的物理像素；旧配置 Dpi=0 时首次只绑定、不改像素。</summary>
    private int OffsetForCurrentDpi(out uint currentDpi)
    {
        currentDpi = _windowDpi == 0 ? 96u : _windowDpi;
        if (_offsetDpi <= 0)
        {
            _offsetDpi = (int)currentDpi;
            return _offsetPx;
        }
        if (_dragging) return _offsetPx;
        return TaskbarLayout.ScaleOffset(_offsetPx, (uint)_offsetDpi, currentDpi);
    }

    // ---------- 位图提交 ----------

    private void EnsureDib(int w, int h)
    {
        if (_dib != IntPtr.Zero && _dibW == w && _dibH == h) return;
        ReleaseDib();

        var bmi = new Native.BITMAPINFO
        {
            bmiHeader = new Native.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,   // 负高度 = 自上而下，与 Bitmap 的行序一致
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            },
        };
        _memDc = Native.CreateCompatibleDC(IntPtr.Zero);
        _dib = Native.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
        _oldDib = Native.SelectObject(_memDc, _dib);
        _dibW = w;
        _dibH = h;
    }

    private void ReleaseDib()
    {
        if (_memDc != IntPtr.Zero)
        {
            if (_oldDib != IntPtr.Zero) Native.SelectObject(_memDc, _oldDib);
            Native.DeleteDC(_memDc);
            _memDc = IntPtr.Zero;
        }
        if (_dib != IntPtr.Zero)
        {
            Native.DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }
        _oldDib = IntPtr.Zero;
        _dibBits = IntPtr.Zero;
        _dibW = _dibH = 0;
    }

    private void Upload(int x, int y)
    {
        if (_bitmap == null) return;
        EnsureDib(_pillW, _pillH);
        if (_dib == IntPtr.Zero) return;

        CopyToDib(_bitmap, _pillW, _pillH);

        var dst = new Native.POINT { X = x, Y = y };
        var size = new Native.SIZE { cx = _pillW, cy = _pillH };
        var src = new Native.POINT { X = 0, Y = 0 };
        var blend = new Native.BLENDFUNCTION
        {
            BlendOp = Native.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = Native.AC_SRC_ALPHA,
        };
        if (!Native.UpdateLayeredWindow(_hwnd, IntPtr.Zero, ref dst, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA))
        {
            Log.Warn($"任务栏贴片：UpdateLayeredWindow 失败，err={Marshal.GetLastWin32Error()}");
            return;
        }
        _lastUpload = (x, y, _pillW, _pillH, _renderVersion);
    }

    private void CopyToDib(Gdi.Bitmap bmp, int w, int h)
    {
        var data = bmp.LockBits(new Gdi.Rectangle(0, 0, w, h), GdiImaging.ImageLockMode.ReadOnly, GdiImaging.PixelFormat.Format32bppPArgb);
        try
        {
            var row = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                Marshal.Copy(row, 0, _dibBits + y * w * 4, row.Length);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    // ---------- 交互 ----------

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var self = _current;
        if (self == null)
            return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
        switch (msg)
        {
                case Native.WM_LBUTTONDOWN:
                    self.OnLButtonDown();
                    return IntPtr.Zero;
                case Native.WM_LBUTTONDBLCLK:
                    self.OnDoubleClick();
                    return IntPtr.Zero;
                case Native.WM_MOUSEMOVE:
                    self.OnMouseMove(lParam);
                    return IntPtr.Zero;
                case Native.WM_MOUSEHOVER:
                    self.OnMouseHover();
                    return IntPtr.Zero;
                case Native.WM_MOUSELEAVE:
                    self.OnMouseLeave();
                    return IntPtr.Zero;
                case Native.WM_MOUSEACTIVATE:
                {
                    // 让 DefWindowProcW 先处理：子窗口默认会把消息发给父窗口（Shell_TrayWnd）。
                    // 只有父窗口要"吃掉消息"时才干预，否则保留原返回值（支持双击等正常行为）。
                    int ret = Native.DefWindowProcW(hwnd, msg, wParam, lParam).ToInt32();
                    if (ret == Native.MA_ACTIVATEANDEAT)
                        return (IntPtr)Native.MA_NOACTIVATE;
                    return (IntPtr)ret;
                }
                case Native.WM_LBUTTONUP:
                    self.OnLButtonUp();
                    return IntPtr.Zero;
                case Native.WM_RBUTTONUP:
                    self.OnRightClick();
                    return IntPtr.Zero;
                case Native.WM_DISPLAYCHANGE:
                case Native.WM_DPICHANGED:
                    // 重建可能 DestroyWindow，绝不能在本过程里同步做——推迟到队列
                    self.RequestRebuild();
                    return IntPtr.Zero;
                case 0x031A: // WM_THEMECHANGED
                case Native.WM_SETTINGCHANGE:
                    self._needRender = true;
                    self._dispatcher.TryEnqueue(self.Update);
                    return IntPtr.Zero;
            }
        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void OnLButtonDown()
    {
        if (_dragging || _locked) return;   // 轮询可能已经先检测到并启动了

        HideTip();
        _hoverId = null;
        _hoverArmed = false;

        // 用当帧可见（已夹紧）的偏移做起点：屏幕变窄贴片贴边时，一拖不会跳回越界前的记忆值
        int gap = (int)Math.Round(EdgeGapDip * Scale);
        int placeOffset = OffsetForCurrentDpi(out uint dpi);
        TaskbarLayout.Place(
            _taskbarRect, _trayRect, _pillW, _pillH, placeOffset, gap, _occupied, out int visible);
        _offsetPx = visible;
        _offsetDpi = (int)dpi;

        _dragging = true;
        _dragStartOffset = visible;

        var p = Native.GetCursorPos();
        _dragStartCursor = _taskbarHorizontal ? p.X : p.Y;
        _pollX = p.X;
        _pollY = p.Y;
        _dragIdleTicks = 0;

        _dragTimer.Interval = TimeSpan.FromMilliseconds(DragTickMs);
    }

    /// <summary>
    /// 常驻轮询（10Hz 起步，拖动中切 60Hz）：Win11 任务栏 XAML 会吃掉子窗口鼠标消息，
    /// 不能靠 WM_LBUTTONDOWN 启动拖动，只能直接读全局按键状态（runtime-pitfalls.md §16.5.1）。
    /// </summary>
    private void OnDragTick()
    {
        if (_noRoom || _wasHidden) return;
        if (_disposed || _locked) return;

        bool btnDown = (Native.GetAsyncKeyState(Native.VK_LBUTTON) & 0x8000) != 0;

        if (!_dragging)
        {
            // 检测按下边缘：上一轮没按、这一轮按了，且光标落在贴片内 → 启动拖动
            if (btnDown && !_btnWasDown)
            {
                var edgePoint = Native.GetCursorPos();
                if (IsCursorInPill(edgePoint)) OnLButtonDown();
            }
            _btnWasDown = btnDown;
            return;
        }

        if (!btnDown)
        {
            EndDrag();
            _btnWasDown = false;
            return;
        }

        var p = Native.GetCursorPos();
        bool moved = p.X != _pollX || p.Y != _pollY;
        _pollX = p.X;
        _pollY = p.Y;

        // 手停住就退到 10Hz：只有真在拖时才需要 60Hz，松手最多晚 100ms 发现
        if (!moved)
        {
            if (++_dragIdleTicks >= DragIdleTicks)
                _dragTimer.Interval = TimeSpan.FromMilliseconds(DragIdleTickMs);
            _btnWasDown = true;
            return;
        }

        _dragIdleTicks = 0;
        _dragTimer.Interval = TimeSpan.FromMilliseconds(DragTickMs);

        int delta = (_taskbarHorizontal ? p.X : p.Y) - _dragStartCursor;
        if (Math.Abs(delta) < DragThresholdPx)
        {
            _btnWasDown = true;
            return;
        }

        int next = _dragStartOffset + delta;
        if (next == _offsetPx)
        {
            _btnWasDown = true;
            return;
        }
        _offsetPx = next;
        ApplyPosition();

        _btnWasDown = btnDown;
    }

    /// <summary>拖动阈值（物理像素）：取系统 SM_CXDRAG/SM_CYDRAG，读不到才按 DIP 兜底。
    /// 低于它只当单击——否则点一下（双击开窗口 / 看提示）就会把位置改掉并落盘。</summary>
    private int DragThresholdPx
    {
        get
        {
            int sys = Native.GetSystemMetrics(_taskbarHorizontal ? Native.SM_CXDRAG : Native.SM_CYDRAG);
            return sys > 0 ? sys : Math.Max(1, (int)Math.Round(DragThresholdFallbackDip * Scale));
        }
    }

    /// <summary>光标当前是否落在贴片矩形内（屏幕坐标）。</summary>
    private bool IsCursorInPill(Native.POINT p)
    {
        if (_hwnd == IntPtr.Zero || !Native.GetWindowRect(_hwnd, out var r)) return false;
        return p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    }

    /// <summary>结束拖动：偏移真变了才写盘（单击一下不该产生一次磁盘写）。</summary>
    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _dragTimer.Interval = TimeSpan.FromMilliseconds(DragIdleTickMs);

        if (_offsetPx == _dragStartOffset) return;
        if (!App.Services.Settings.TryPatch(s =>
        {
            s.TaskbarBatteryOffsetX = _offsetPx;
            s.TaskbarBatteryOffsetDpi = _offsetDpi;
        }))
        {
            LoadOffsetFromSettings();
            _dispatcher.TryEnqueue(Update);
            return;
        }
        Log.Debug($"任务栏贴片：拖动结束，offset={_offsetPx} dpi={_offsetDpi}");
    }

    private void OnMouseMove(IntPtr lParam)
    {
        if (_dragging)
        {
            var p = Native.GetCursorPos();
            // 只沿任务栏方向拖：横向任务栏走 X，竖向走 Y（斜着拖不会把贴片拽离任务栏）
            int delta = (_taskbarHorizontal ? p.X : p.Y) - _dragStartCursor;
            if (Math.Abs(delta) < DragThresholdPx) return;   // 与轮询路径同一条阈值，别绕过去
            _offsetPx = _dragStartOffset + delta;
            ApplyPosition();
            return;
        }

        long lp = lParam.ToInt64();
        int x = unchecked((short)(lp & 0xFFFF));
        int y = unchecked((short)(lp >> 16));
        string? id = HitIdAt(x, y);

        if (id != _hoverId)
        {
            HideTip();
            _hoverId = id;
            _hoverArmed = false;
        }

        // 已在等 WM_MOUSEHOVER 时不要再 Track——会把悬停计时清零
        if (_hoverArmed) return;

        // 悬停用 TME_HOVER（WndProc 里启 DispatcherQueueTimer 不可靠）；一次 Track 同时带上 LEAVE
        ArmMouseTracking(hover: _hoverId != null && !_tipVisible);
    }

    private void OnMouseHover()
    {
        _hoverArmed = false;
        if (_disposed || _dragging || _hoverId == null) return;
        int i = IndexOfHit(_hoverId);
        if (i < 0) return;
        ShowTip(_hits[i]);
        ArmMouseTracking(hover: false);
    }

    private void OnMouseLeave()
    {
        _hoverArmed = false;
        _hoverId = null;
        HideTip();
    }

    private void ArmMouseTracking(bool hover)
    {
        if (_hwnd == IntPtr.Zero) return;
        var tme = new Native.TRACKMOUSEEVENT
        {
            cbSize = (uint)Marshal.SizeOf<Native.TRACKMOUSEEVENT>(),
            dwFlags = hover ? Native.TME_HOVER | Native.TME_LEAVE : Native.TME_LEAVE,
            hwndTrack = _hwnd,
            dwHoverTime = HoverDelayMs(),
        };
        if (Native.TrackMouseEvent(ref tme) && hover)
            _hoverArmed = true;
    }

    private static uint HoverDelayMs()
    {
        uint ms = 400;
        Native.SystemParametersInfoW(Native.SPI_GETMOUSEHOVERTIME, 0, ref ms, 0);
        return ms == 0 ? 400u : ms;
    }

    private string? HitIdAt(int clientX, int clientY)
    {
        // 直接线性扫 _hits：鼠标移动很频繁，别再为 HitTest 拷一个数组。
        for (int i = 0; i < _hits.Count; i++)
        {
            var hit = _hits[i];
            if (clientX >= hit.X && clientX < hit.X + hit.Width &&
                clientY >= hit.Y && clientY < hit.Y + hit.Height) return hit.Id;
        }
        return null;
    }

    private void RepositionTipIfStillHovering()
    {
        if (_shownTipId == null) return;
        int i = IndexOfHit(_shownTipId);
        if (i < 0)
        {
            HideTip();
            return;
        }
        ShowTip(_hits[i]);
    }

    private int IndexOfHit(string id)
    {
        for (int i = 0; i < _hits.Count; i++)
            if (_hits[i].Id == id) return i;
        return -1;
    }

    private void ShowTip(TaskbarPillRenderer.HitChip chip)
    {
        if (_hwnd == IntPtr.Zero || string.IsNullOrEmpty(chip.Tip)) return;
        EnsureTipWindow();
        if (_tipHwnd == IntPtr.Zero) return;

        using var bmp = TaskbarTipRenderer.Render(
            chip.Tip, TaskbarTipRenderer.SkinFor(IsLightTheme()), Scale,
            out int fullW, out int fullH, out int shadowPx, out int bubbleW, out int bubbleH);
        // PlaceTooltip 按气泡本体摆，窗口再外扩阴影边距
        if (!TryChipScreenRect(chip, out var chipScreen)) return;
        var work = WorkAreaNearPill();
        int gap = (int)Math.Round(TipGapDip * Scale);
        var (tx, ty) = TaskbarLayout.PlaceTooltip(_taskbarRect, chipScreen, bubbleW, bubbleH, gap, work);

        UploadTip(bmp, tx - shadowPx, ty - shadowPx, fullW, fullH);
        Native.ShowWindow(_tipHwnd, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(_tipHwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        _tipVisible = true;
        _shownTipId = chip.Id;
    }

    private void EnsureTipDib(int w, int h)
    {
        if (_tipDib != IntPtr.Zero && _tipDibW == w && _tipDibH == h) return;
        ReleaseTipDib();

        var bmi = new Native.BITMAPINFO
        {
            bmiHeader = new Native.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            },
        };
        _tipMemDc = Native.CreateCompatibleDC(IntPtr.Zero);
        _tipDib = Native.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out _tipDibBits, IntPtr.Zero, 0);
        _tipOldDib = Native.SelectObject(_tipMemDc, _tipDib);
        _tipDibW = w;
        _tipDibH = h;
    }

    private void ReleaseTipDib()
    {
        if (_tipMemDc != IntPtr.Zero)
        {
            if (_tipOldDib != IntPtr.Zero) Native.SelectObject(_tipMemDc, _tipOldDib);
            Native.DeleteDC(_tipMemDc);
            _tipMemDc = IntPtr.Zero;
        }
        if (_tipDib != IntPtr.Zero)
        {
            Native.DeleteObject(_tipDib);
            _tipDib = IntPtr.Zero;
        }
        _tipOldDib = IntPtr.Zero;
        _tipDibBits = IntPtr.Zero;
        _tipDibW = _tipDibH = 0;
    }

    private void UploadTip(Gdi.Bitmap bmp, int x, int y, int w, int h)
    {
        if (_tipHwnd == IntPtr.Zero) return;
        EnsureTipDib(w, h);
        if (_tipDib == IntPtr.Zero) return;

        var data = bmp.LockBits(new Gdi.Rectangle(0, 0, w, h), GdiImaging.ImageLockMode.ReadOnly, GdiImaging.PixelFormat.Format32bppPArgb);
        try
        {
            var row = new byte[w * 4];
            for (int rowY = 0; rowY < h; rowY++)
            {
                Marshal.Copy(data.Scan0 + rowY * data.Stride, row, 0, row.Length);
                Marshal.Copy(row, 0, _tipDibBits + rowY * w * 4, row.Length);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        var dst = new Native.POINT { X = x, Y = y };
        var size = new Native.SIZE { cx = w, cy = h };
        var src = new Native.POINT { X = 0, Y = 0 };
        var blend = new Native.BLENDFUNCTION
        {
            BlendOp = Native.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = Native.AC_SRC_ALPHA,
        };
        if (!Native.UpdateLayeredWindow(_tipHwnd, IntPtr.Zero, ref dst, ref size, _tipMemDc, ref src, 0, ref blend, Native.ULW_ALPHA))
            Log.Warn($"任务栏贴片：提示 UpdateLayeredWindow 失败，err={Marshal.GetLastWin32Error()}");
    }

    private bool TryChipScreenRect(TaskbarPillRenderer.HitChip chip, out PixelRect rect)
    {
        rect = default;
        if (_hwnd == IntPtr.Zero || !Native.GetWindowRect(_hwnd, out var wr)) return false;
        rect = new PixelRect(wr.Left + chip.X, wr.Top + chip.Y, chip.Width, chip.Height);
        return true;
    }

    private PixelRect WorkAreaNearPill()
    {
        if (_hwnd == IntPtr.Zero) return default;
        var mon = Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST);
        if (mon == IntPtr.Zero) return default;
        var info = new Native.MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<Native.MONITORINFOEX>() };
        if (!Native.GetMonitorInfoW(mon, ref info)) return default;
        var r = info.rcWork;
        return new PixelRect(r.Left, r.Top, r.Width, r.Height);
    }

    private void HideTip()
    {
        if (_tipHwnd != IntPtr.Zero && Native.IsWindow(_tipHwnd))
            Native.ShowWindow(_tipHwnd, Native.SW_HIDE);
        _tipVisible = false;
        _shownTipId = null;
    }

    private void OnLButtonUp() => EndDrag();

    private void OnDoubleClick()
    {
        if (_dragging) EndDrag();
        TrayService.ShowMainWindow();
    }

    private void OnRightClick()
    {
        HideTip();
        var p = Native.GetCursorPos();
        AppPopupMenu.Show(_hwnd, p.X, p.Y, _locked, locked => App.Services.TaskbarBattery?.SetLockPosition(locked));
    }

    // ---------- 环境 ----------

    /// <summary>任务栏所在显示器的缩放。贴片是它的子窗口，按任务栏的 DPI 而不是自己的。</summary>
    private float Scale
    {
        get => _windowDpi == 0 ? 1f : _windowDpi / 96f;
    }

    private uint TaskbarDpi() =>
        _taskbar != IntPtr.Zero ? Native.GetDpiForWindow(_taskbar) : 0;

    internal static bool IsLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int value) return value != 0;
        }
        catch (Exception ex)
        {
            Log.InfoThrottled("taskbar-theme", ex.Message, TimeSpan.FromMinutes(5));
        }
        var background = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
        return background.R * 299 + background.G * 587 + background.B * 114 >= 128000;
    }
}
