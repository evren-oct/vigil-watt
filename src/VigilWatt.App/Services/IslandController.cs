using VigilWatt.Core.Notifications;
using Microsoft.UI.Dispatching;
using System.Runtime.InteropServices;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 管理桌面岛的窗口、显示条件、外设快照与提醒分流。
/// 2026/12/29 23:34:44 agent
/// </summary>
internal sealed class IslandController : IDisposable
{
    private readonly AppServices _app;
    private readonly DispatcherQueue _ui;
    private readonly DispatcherQueueTimer _batch;
    private readonly DispatcherQueueTimer _environment;
    private readonly Dictionary<string, DeviceStatus> _pending = new();
    private IslandWindow? _window;
    private int _queued;
    private bool _disposed;
    private bool _suppressed;
    private bool _hidden;
    private bool _subscribed;
    internal IslandOptions Options => _app.Settings.Island;
    internal bool Visible => _window != null && !_hidden && !_suppressed;
    internal bool HasWindow => _window != null;
    internal bool Hidden => _hidden;
    internal UpdateCoordinator Updates { get; }

    public IslandController(AppServices app)
    {
        _app = app;
        _ui = app.MainWindow!.DispatcherQueue;
        Updates = new(this);
        _batch = _ui.CreateTimer();
        _batch.Interval = TimeSpan.FromMilliseconds(350);
        _batch.IsRepeating = false;
        _batch.Tick += (_, _) => DeliverLow();
        _environment = _ui.CreateTimer();
        _environment.Interval = TimeSpan.FromSeconds(2);
        _environment.Tick += (_, _) => CheckEnvironment();
        app.Manager.LowBatteryDetected += Low;
    }

    public void Apply()
    {
        if (_disposed || !Options.Enabled)
        {
            _hidden = false;
            Destroy();
            return;
        }
        if (_hidden) return;
        if (_window != null)
        {
            try
            {
                _environment.Stop();
                CheckEnvironment();
                _window?.ApplyAppearance();
                if (_window != null && Options.Quiet) _environment.Start();
            }
            catch (Exception ex) { Fail(ex); }
            return;
        }
        try
        {
            _window = new IslandWindow();
            _window.Initialize(this);
            _suppressed = true;
            CheckEnvironment();
            if (_window != null && Options.Quiet) _environment.Start();
        }
        catch (Exception ex) { Fail(ex); }
    }

    public void Toggle()
    {
        if (_hidden) { _hidden = false; Apply(); return; }
        _hidden = true;
        Destroy();
    }

    public void Focus()
    {
        if (_hidden) Toggle();
        if (Visible) _window!.EnterKeyboard();
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    internal bool QuietNow()
    {
        if (!Options.Quiet) return false;
        if (SHQueryUserNotificationState(out var state) != 0 || state is not (5 or 7)) return true;
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || hwnd == GetShellWindow() || hwnd == _window?.Handle) return false;
        if (Native.ClassNameOf(hwnd) is "WorkerW" or "Progman" or "Shell_TrayWnd") return false;
        if (!Native.GetWindowRect(hwnd, out var rect)) return true;
        var area = _window?.Screen.Bounds;
        return area is { } b && rect.Left <= b.Left && rect.Top <= b.Top &&
            rect.Right >= b.Left + b.Width && rect.Bottom >= b.Top + b.Height;
    }

    internal void EnvironmentChanged() => CheckEnvironment();

    private void CheckEnvironment()
    {
        if (_window == null) return;
        try
        {
            var moved = _window.ResolveScreen();
            var quiet = QuietNow();
            if (quiet != _suppressed)
            {
                _suppressed = quiet;
                Subscribe(!quiet);
                if (quiet) _window.Suspend();
                else
                {
                    Refresh();
                    _window?.Present();
                    Updates.Resume();
                }
            }
            else if (!quiet && moved) _window.Reflow();
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Subscribe(bool enable)
    {
        if (enable == _subscribed) return;
        _subscribed = enable;
        if (enable)
        {
            _app.Manager.DeviceUpdated += Changed;
            _app.Manager.DevicesChanged += QueueRefresh;
        }
        else
        {
            _app.Manager.DeviceUpdated -= Changed;
            _app.Manager.DevicesChanged -= QueueRefresh;
        }
    }

    private void Changed(DeviceStatus _) => QueueRefresh();

    public void QueueRefresh()
    {
        if (Interlocked.Exchange(ref _queued, 1) != 0) return;
        _ui.TryEnqueue(() =>
        {
            Interlocked.Exchange(ref _queued, 0);
            Refresh();
        });
    }

    private void Refresh()
    {
        if (!Visible) return;
        try
        {
            var devices = _app.Manager.Devices.Where(d => d.Source != DeviceSource.System).Select(d => DevicePresentation.Apply(d.Clone(), _app.Settings)).ToArray();
            _window!.Refresh(devices);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private void Low(DeviceStatus device)
    {
        var snapshot = device.Clone();
        _ui.TryEnqueue(() =>
        {
            if (_disposed) return;
            _pending[snapshot.Id] = snapshot;
            if (!_batch.IsRunning) _batch.Start();
        });
    }

    internal DeviceStatus? CurrentLow(DeviceStatus signal)
    {
        var current = _app.Manager.Find(signal.Id);
        return NotificationPolicy.StillLow(signal, current, _app.Settings.LowBatteryThreshold,
            _app.Settings.IgnoredDevices.ContainsKey(signal.Id))
            ? DevicePresentation.Apply(current!.Clone(), _app.Settings) : null;
    }

    private void DeliverLow()
    {
        var valid = _pending.Values.Select(CurrentLow).OfType<DeviceStatus>().OrderBy(d => d.BatteryPercent).ToArray();
        _pending.Clear();
        if (valid.Length == 0) return;
        try
        {
            if (NotificationDelivery.Battery(Options.SystemBatteryAlert, Visible && QuietNow(), Visible,
                Updates.Stage is UpdateStage.Confirming or UpdateStage.Downloading or UpdateStage.Applying)
                == Delivery.Island && _window!.ShowLow(valid)) return;
        }
        catch (Exception ex) { Fail(ex); }
        _app.Tray.ShowLowBattery(valid[0], valid.Length - 1);
    }

    internal bool OfferUpdate()
    {
        try { return Visible && !QuietNow() && _window!.ShowUpdate(); }
        catch (Exception ex) { Fail(ex); return false; }
    }

    internal void UpdateChanged() => _window?.UpdateChanged();
    internal void ClearUpdate() => _window?.ClearUpdate();
    internal void RefreshForLanguage() => _window?.RefreshForLanguage();

    internal void Fail(Exception ex)
    {
        Log.Warn($"灵动岛显示失败，回退系统提醒：{ex}");
        Destroy();
    }

    private void Destroy()
    {
        _environment.Stop();
        Subscribe(false);
        var window = _window;
        _window = null;
        window?.Shutdown();
    }

    public void Dispose()
    {
        _disposed = true;
        _batch.Stop();
        _app.Manager.LowBatteryDetected -= Low;
        Updates.Dispose();
        Destroy();
    }
}
