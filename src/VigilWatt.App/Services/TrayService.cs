using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 托盘图标，纯 Win32 实现（Shell_NotifyIcon + 原生弹出菜单）：
/// 2026/10/06 15:53:36 xliu
/// - 图标实时渲染最低电量设备的百分比数字 - 左键单击/双击打开主窗口，右键弹菜单（设备列表 + 打开主窗口 + 退出） - 低电量用 NIF_INFO 气泡提醒
/// </summary>
public sealed class TrayService : IDisposable
{
    private const uint CallbackMessage = 0x8C40; // WM_APP 区间内任意未占用值
    private const uint IdOpen = 1;
    private const uint IdExit = 2;
    private const uint IdDeviceBase = 10;

    private static TrayService? _instance;

    private IntPtr _hwnd;
    private bool _iconAdded;
    internal bool HasIcon => _hwnd != IntPtr.Zero && _iconAdded;
    private IntPtr _currentHIcon;
    private (int? Percent, bool Charging, string Tip)? _lastIconKey;
    private uint _taskbarCreatedMessage;
    /// <summary>刷新请求是否已排队（1 = 已排）。设备事件每轮会连打好几次，靠它合并成一次。</summary>
    private int _updateQueued;

    /// <summary>插拔处理是否已排队（1 = 有一轮在跑），用来把同一秒内的多条广播合并成一次。</summary>
    private int _deviceChangeQueued;

    private readonly AppServices _services;
    private readonly DispatcherQueueHandler _updateHandler;

    public TrayService(AppServices services)
    {
        _services = services;
        _updateHandler = UpdateQueued;
        _instance = this;
    }

    public void Initialize()
    {
        CreateMessageWindow();
        UpdateIcon();
        if (HasIcon) Log.Info("托盘图标已创建");
        else Log.Warn("托盘图标不可用，保留主窗口入口");
    }

    /// <summary>
    /// 请求刷新托盘图标与提示文字。
    ///
    /// 设备事件来自后台线程且一轮里可能连打十几次，所以这里：① **合并**——同一时刻只排一次队，
    /// 多余请求直接丢掉（下一次渲染本来就包含最新状态）；② **回 UI 线程**——避免和 Dispose 抢 _currentHIcon。
    ///
    /// 必须由设备事件驱动：UpdateIcon 以前只在 Initialize 和 explorer 重启时各调一次，
    /// 而启动那一刻设备还没扫出来，于是托盘提示永远停在"暂无在线设备"。
    /// </summary>
    public void RequestUpdate()
    {
        if (Interlocked.Exchange(ref _updateQueued, 1) == 1) return;   // 已排队，合并掉

        var queue = _services.MainWindow?.DispatcherQueue;
        if (queue == null)
        {
            Interlocked.Exchange(ref _updateQueued, 0);
            UpdateIcon();                       // 窗口还没建好（极早期），就地渲染
            return;
        }

        if (!queue.TryEnqueue(_updateHandler))
        {
            Interlocked.Exchange(ref _updateQueued, 0);   // 队列已关闭（退出中），忽略本次
        }
    }

    private void UpdateQueued()
    {
        Interlocked.Exchange(ref _updateQueued, 0);
        UpdateIcon();
    }

    // ---------- 消息窗口 ----------

    private static readonly Native.WndProcDele WndProcDele = WndProc;

    private void CreateMessageWindow()
    {
        var className = "VigilWatt_TrayWnd_" + Guid.NewGuid().ToString("N");
        var hInstance = Native.GetModuleHandleW(null);

        var wc = new Native.WNDCLASSW
        {
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProcDele),
            hInstance = hInstance,
            lpszClassName = className,
        };
        Native.RegisterClassW(ref wc);

        // 普通的隐藏顶层窗口（从不 Show），比 message-only 窗口兼容性更稳
        _hwnd = Native.CreateWindowExW(0, className, "VigilWattTray", 0, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero)
        {
            Log.Error($"托盘消息窗口创建失败: {Marshal.GetLastWin32Error()}");
            return;
        }
        Log.Info($"托盘消息窗口 hwnd=0x{_hwnd:X} class={className}");

        _taskbarCreatedMessage = Native.RegisterWindowMessageW("TaskbarCreated");
    }

    private static IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var self = _instance;
        if (self != null)
        {
            if (msg == CallbackMessage)
            {
                self.HandleTrayMessage((uint)lParam);
                return IntPtr.Zero;
            }
            // explorer 重启后任务栏重建，重新挂图标
            if (self._taskbarCreatedMessage != 0 && msg == self._taskbarCreatedMessage)
            {
                self._iconAdded = false;
                self.UpdateIcon();
                return IntPtr.Zero;
            }
            // 拔掉设备：立刻做消失检测（不认领），否则要等 15 秒/60 秒节拍才拆会话（见 code-flow.md §2.3）
            if (msg == Native.WM_DEVICECHANGE)
            {
                // 留 Info 档：这条是"广播到底有没有到窗口"的唯一证据，开发版默认 Info 也能看见
                Log.Info($"设备变更广播: wParam=0x{wParam:X4}");
                // 只认 DBT_DEVNODES_CHANGED：它是广播给所有顶层窗口的。DBT_DEVICEARRIVAL /
                // DBT_DEVICEREMOVECOMPLETE 要先 RegisterDeviceNotification 才会送到窗口，没注册写了也不会命中。
                if ((uint)wParam == Native.DBT_DEVNODES_CHANGED) self.ScheduleDeviceChange();
            }
        }
        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>插拔广播合并成 300ms 后的一轮消失检测。WndProc 在 UI 线程上，扫描必须扔后台。</summary>
    private void ScheduleDeviceChange()
    {
        if (Interlocked.Exchange(ref _deviceChangeQueued, 1) == 1) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300).ConfigureAwait(false);
                await _services.Manager.RequestReconcileAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warn("插拔移除检测失败: " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _deviceChangeQueued, 0);
            }
        });
    }

    private void HandleTrayMessage(uint mouseMessage)
    {
        Log.Debug($"收到托盘回调: 0x{mouseMessage:X4}");
        if (mouseMessage == Native.WM_LBUTTONUP || mouseMessage == Native.WM_LBUTTONDBLCLK
            || mouseMessage == Native.NIN_BALLOONUSERCLICK)
        {
            ShowMainWindow();
        }
        else if (mouseMessage == Native.WM_RBUTTONUP)
        {
            ShowContextMenu();
        }
    }

    // ---------- 图标渲染 ----------

    /// <summary>当前托盘要表达的状态：最低电量、是否充电、提示文字。只读，不画图。</summary>
    private (int? Percent, bool Charging, string Tip) Describe()
    {
        DeviceStatus? lowest = null;
        foreach (var d in _services.Manager.Devices)
        {
            if (!d.IsOnline || d.BatteryPercent is not { } p) continue;
            // 本机电量不参与托盘的"最低电量"取值（用户 2026-10-06 明确）：笔记本正常用到 30% 是常态，
            // 让它把托盘染红会盖掉"外设快没电了"这个真正的信号。它仍进设备列表/小组件/历史统计。
            if (d.Source == DeviceSource.System) continue;
            if (lowest == null || p < lowest.BatteryPercent) lowest = d;
        }

        int? percent = lowest?.BatteryPercent;
        bool charging = lowest != null && DeviceStatusFormatter.IsCharging(lowest.Charging);

        var tip = lowest == null
            ? Strings.Current.Get("Tray_NoDevices")
            : $"VigilWatt · {DevicePresentation.DisplayName(lowest.Id, lowest.DisplayName, _services.Settings)} {lowest.BatteryPercent}%";
        return (percent, charging, tip);
    }

    private static IntPtr RenderIcon(int? percent, bool charging)
    {
        using var bmp = new System.Drawing.Bitmap(32, 32);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(System.Drawing.Color.Transparent);

            var color = UiPalette.ToDrawing(
                UiPalette.BatteryLevel(percent, charging));

            using var brush = new System.Drawing.SolidBrush(color);
            g.FillEllipse(brush, 2, 2, 28, 28);

            string text = charging ? "⚡" : percent.HasValue
                ? percent.Value.ToString()
                : "–";
            using var font = new System.Drawing.Font("Segoe UI", text.Length >= 3 ? 11f : 14f,
                System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            var size = g.MeasureString(text, font);
            using var white = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            g.DrawString(text, font, white, 16 - size.Width / 2, 16 - size.Height / 2 + 1);
        }
        return bmp.GetHicon();
    }

    public void UpdateIcon()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            var state = Describe();
            // 电量/充电/提示都没变就别重画：GDI+ 建位图 + Shell_NotifyIcon 频繁重画纯属浪费。
            if (_iconAdded && _lastIconKey is { } last && state.Equals(last)) return;

            var hIcon = RenderIcon(state.Percent, state.Charging);
            var oldIcon = _currentHIcon;

            var data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
            };
            bool ok;
            if (!_iconAdded)
            {
                data.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP;
                data.uCallbackMessage = CallbackMessage;
                data.hIcon = hIcon;
                data.szTip = state.Tip;
                ok = Native.Shell_NotifyIconW(Native.NIM_ADD, ref data);
                _iconAdded = ok;
            }
            else
            {
                data.uFlags = Native.NIF_ICON | Native.NIF_TIP;
                data.hIcon = hIcon;
                data.szTip = state.Tip;
                ok = Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
            }

            if (ok)
            {
                _currentHIcon = hIcon;
                _lastIconKey = state;
                if (oldIcon != IntPtr.Zero) Native.DestroyIcon(oldIcon);
                // 只在提示真正变化时打日志（轮询期间会频繁刷新），而"提示变了没有"正是排查托盘问题
                // 最想知道的信息。去重状态由 Log.InfoOnChange 按 key 维护。
                Log.InfoOnChange("tray-tip", state.Tip, $"托盘提示已更新: {state.Tip}");
            }
            else
            {
                Native.DestroyIcon(hIcon);
                Log.Warn("Shell_NotifyIcon 失败");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"托盘图标更新失败: {ex.Message}");
        }
    }

    // ---------- 右键菜单 ----------

    private void ShowContextMenu()
    {
        Log.Info("托盘右键菜单打开");
        var menu = Native.CreatePopupMenu();
        try
        {
            uint deviceIndex = 0;
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)IdOpen, Strings.Current.Get("Tray_OpenMain"));
            Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);

            foreach (var raw in _services.Manager.Devices)
            {
                var d = DevicePresentation.Apply(raw, _services.Settings);
                deviceIndex++;
                var text = d.IsOnline
                    ? $"{d.DisplayName}　{DeviceStatusFormatter.PercentText(d.BatteryPercent, "?")}" +
                      (DeviceStatusFormatter.IsCharging(d.Charging) ? " ⚡" : "")
                    : Strings.Current.Format("S_efbd839ee3", d.DisplayName);
                Native.AppendMenuW(menu, Native.MF_STRING | Native.MF_GRAYED,
                    (IntPtr)(IdDeviceBase + deviceIndex), text);
            }

            Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);
            if (App.Services.Settings.Island.Enabled)
            {
                Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)30001, App.Services.Island.Hidden ? Strings.Current.Get("S_914c7bc0b2") : Strings.Current.Get("S_0d66c62a39"));
                Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)30002, Strings.Current.Get("S_bf0b5ae1de"));
            }
            Native.AppendMenuW(menu, Native.MF_STRING, (IntPtr)IdExit, Strings.Current.Get("Tray_Exit"));

            // TrackPopupMenu 前必须 SetForegroundWindow，否则点击菜单外区域不会关闭
            Native.SetForegroundWindow(_hwnd);
            var pos = Native.GetCursorPos();
            var cmd = (uint)Native.TrackPopupMenuEx(menu,
                Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, pos.X, pos.Y, _hwnd, IntPtr.Zero);

            if (cmd == IdOpen) ShowMainWindow();
            else if (cmd == 30001) App.Services.Island.Toggle();
            else if (cmd == 30002) App.Services.Island.Focus();
            else if (cmd == IdExit) Exit();
        }
        finally
        {
            Native.DestroyMenu(menu);
        }
    }

    // ---------- 窗口与退出 ----------

    public static void ShowMainWindow()
    {
        Log.Info("打开主窗口被调用");
        var window = App.Services.MainWindow;
        if (window == null) return;
        WorkingSetTrim.Cancel();   // 刚裁完又显示，先取消，免得整页缺页回来
        try
        {
            window.EnsureContent();
            window.AppWindow.Show();
            window.Activate();
            Native.SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(window));
        }
        catch (Exception ex)
        {
            // 异常不能穿过原生 WndProc 边界。
            Log.Error("打开主窗口失败", ex);
            StartupGuard.Warn(Strings.Current.Get("S_c2b021260d"), ex.Message);
        }
    }

    private static void Exit()
    {
        Log.Info("用户退出应用");
        _instance?.Dispose();
        // 释放 HID 句柄 / Timer / SQLite 连接——不释放会把 dongle 会话占死，之后必须重插拔（safety.md §2 事故二）。
        // 以前 AppServices.Dispose 全仓无人调用（CR-07），这里是它唯一的真实退出路径。
        try { App.Services.Dispose(); } catch (Exception ex) { Log.Warn($"退出时资源释放失败: {ex.Message}"); }
        // 退出收尾：释放单实例互斥量 + 刷盘并释放 app.log 句柄。与 ProcessExit 兜底互为保险。
        App.ShutdownLogging();
        Environment.Exit(0);
    }

    /// <summary>
    /// 供其它入口（小组件右键菜单）调用的退出通道：与托盘右键"退出"同一条路，保证都会先摘掉
    /// 托盘图标再结束进程，避免任务栏残留一个点不动的图标。
    /// </summary>
    public static void ExitApplication() => Exit();

    // ---------- 低电量气泡 ----------

    public void ShowLowBattery(DeviceStatus device, int others = 0)
    {
        try
        {
            var data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = Native.NIF_INFO,
                szInfo = Strings.Current.Format("S_c4f7f99b66", device.DisplayName, device.BatteryPercent),
                szInfoTitle = others == 0 ? Strings.Current.Get("Tray_LowBatteryTitle") : Strings.Current.Format("S_232036d853", others),
                dwInfoFlags = Native.NIIF_WARNING,
            };
            Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
        }
        catch (Exception ex)
        {
            Log.Warn($"低电量气泡失败: {ex.Message}");
        }
    }

    public void ShowUpdateAvailable(string version)
    {
        ShowBalloon(Strings.Current.Get("Tray_UpdateAvailableTitle"),
            Strings.Current.Format("S_fde1d5015f", version));
    }

    public void ShowUpdateDownloading(string version) =>
        ShowBalloon(Strings.Current.Get("Tray_UpdateDownloadingTitle"), Strings.Current.Format("S_35b3b6ff9b", version));

    public void ShowUpdateDownloadDone(string version) =>
        ShowBalloon(Strings.Current.Get("Tray_UpdateDownloadDoneTitle"), Strings.Current.Format("S_b67121e04d", version));

    public void ShowUpdateDownloadFailed(string detail)
    {
        var msg = string.IsNullOrWhiteSpace(detail) ? Strings.Current.Get("Tray_UpdateDownloadFailedRetry") : TrimBalloon(detail);
        ShowBalloon(Strings.Current.Get("Tray_UpdateDownloadFailedTitle"), msg);
    }

    private void ShowBalloon(string title, string body)
    {
        try
        {
            var data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
                uFlags = Native.NIF_INFO,
                szInfo = TrimBalloon(body),
                szInfoTitle = TrimBalloon(title, 63),
                dwInfoFlags = Native.NIIF_INFO,
            };
            Native.Shell_NotifyIconW(Native.NIM_MODIFY, ref data);
        }
        catch (Exception ex)
        {
            Log.Warn($"更新提示气泡失败: {ex.Message}");
        }
    }

    /// <summary>NOTIFYICONDATA 标题/正文有固定缓冲，超出会截断或失败。</summary>
    private static string TrimBalloon(string text, int max = 255)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    public void Dispose()
    {
        if (_iconAdded && _hwnd != IntPtr.Zero)
        {
            var data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<Native.NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
            };
            Native.Shell_NotifyIconW(Native.NIM_DELETE, ref data);
            _iconAdded = false;
        }
        if (_currentHIcon != IntPtr.Zero)
        {
            Native.DestroyIcon(_currentHIcon);
            _currentHIcon = IntPtr.Zero;
        }
    }
}
