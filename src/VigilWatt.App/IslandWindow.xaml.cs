using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using VigilWatt.App.Services;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;
using Windows.UI.ViewManagement;
using VirtualKey = Windows.System.VirtualKey;

namespace VigilWatt.App;

/// <summary>
/// 功 能： 约束原生桌面岛的工作区、激活行为、交互与计时。
/// 2026/12/29 23:34:44 agent
/// </summary>
public sealed partial class IslandWindow : Window
{
    private enum Mode { Capsule, QuickDevice, QuickSystem, Panel }
    private enum Overlay { None, Low, Update }
    private Mode _mode;
    private Overlay _overlay;
    private int _tab;
    private bool _pinned, _inside, _keyboard, _closed, _dirty = true, _shown;
    private IslandController _owner = null!;
    private IslandOptions Options => _owner.Options;
    private readonly UISettings _ui = new();
    private readonly AccessibilitySettings _access = new();
    private DispatcherQueueTimer _hover = null!, _expire = null!;
    private readonly NotificationClock _clock = new();
    internal nint Handle { get; private set; }
    internal MonitorScreen Screen { get; private set; }
    private DeviceStatus[] _devices = [];
    private DeviceStatus? _selected;
    private DeviceStatus[] _low = [];
    private bool Compact => _overlay == Overlay.Low ||
        (_overlay == Overlay.Update && _owner.Updates.Stage == UpdateStage.Available);

    public IslandWindow() => InitializeComponent();

    internal void Initialize(IslandController owner)
    {
        _owner = owner;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.Title = "VigilWatt Island";
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = p.IsMinimizable = p.IsMaximizable = false;
            p.IsAlwaysOnTop = true;
        }
        TransparentWindowSurface.Apply(this);
        SetKeyboard(false);
        Shell.SizeChanged += (_, e) =>
        {
            if (!_closed && _shown && e.NewSize.Width > 0 &&
                (Math.Abs(e.NewSize.Width * Options.Scale / 100 - Zoom.Width) > 0.5 ||
                 Math.Abs(e.NewSize.Height * Options.Scale / 100 - Zoom.Height) > 0.5))
                DispatcherQueue.TryEnqueue(() => { if (!_closed && _shown) Reflow(); });
        };
        Root.RequestedTheme = (ElementTheme)Options.Theme;
        _hover = DispatcherQueue.CreateTimer();
        _hover.IsRepeating = false;
        _hover.Tick += (_, _) =>
        {
            if (_closed || !_shown || _overlay != Overlay.None) return;
            if (_inside && _mode == Mode.Capsule) Open(Mode.Panel);
            else if (!_inside && !_pinned && !_keyboard) Open(Mode.Capsule);
        };
        _expire = DispatcherQueue.CreateTimer();
        _expire.IsRepeating = false;
        _expire.Tick += (_, _) => { if (Compact && !_inside && !_keyboard) Dismiss(); };
        Root.PointerEntered += (_, _) => Pointer(true);
        Root.PointerExited += (_, _) => Pointer(false);
        Root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            SetKeyboard(false);
            if (_overlay != Overlay.None) Dismiss();
            else { _pinned = false; Open(Mode.Capsule); }
        };
        Activated += (_, e) =>
        {
            if (!_closed && _keyboard && e.WindowActivationState == WindowActivationState.Deactivated)
            {
                SetKeyboard(false);
                Pointer(_inside);
            }
        };
        Root.Loaded += (_, _) =>
        {
            if (_closed) return;
            TransparentWindowSurface.Apply(this);
            Root.XamlRoot.Changed += ScaleChanged;
            Reflow();
        };
        TransparentWindowSurface.LayoutChanged[Handle] = () =>
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed) return;
                _dirty = true;
                _owner.EnvironmentChanged();
            });
        AppWindow.Closing += (_, e) =>
        {
            if (_closed) return;
            e.Cancel = true;
            DispatcherQueue.TryEnqueue(() => { if (!_closed) _owner.Toggle(); });
        };
    }

    private double _dpi;
    private void ScaleChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!_closed && Math.Abs(_dpi - sender.RasterizationScale) > .001) Reflow();
    }

    private void SetKeyboard(bool on)
    {
        _keyboard = on;
        long style = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64() | Native.WS_EX_TOOLWINDOW;
        Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, (nint)(on
            ? style & ~Native.WS_EX_NOACTIVATE : style | Native.WS_EX_NOACTIVATE));
    }

    internal void EnterKeyboard()
    {
        _hover.Stop();
        SetKeyboard(true);
        Pause();
        if (_overlay == Overlay.None) Open(Mode.Panel);
        Activate();
        Native.SetForegroundWindow(Handle);
        (FocusManager.FindFirstFocusableElement(Body) as UIElement)?.Focus(FocusState.Keyboard);
    }

    internal bool ResolveScreen()
    {
        if (!_dirty) return false;
        _dirty = false;
        Screen = MonitorSelection.Resolve(MonitorCatalog.AllScreens(), Options.Screen, out _)
            ?? throw new InvalidOperationException("未找到可用工作区");
        return true;
    }

    internal void Reflow()
    {
        if (_closed || !_shown) return;
        var work = Screen.WorkArea;
        _dpi = Root.XamlRoot?.RasterizationScale ?? Math.Max(1, Native.GetDpiForWindow(Handle) / 96d);
        var scale = Options.Scale / 100d;
        var unit = scale * _dpi;
        var maxWidth = Math.Max(1, work.Width / unit - 8);
        var maxHeight = Math.Max(1, work.Height / unit - 24);
        Material.Opacity = _access.HighContrast || !_ui.AdvancedEffectsEnabled ||
            !WidgetCompat.SupportsDwmRoundedCorner(Environment.OSVersion.Version.Build) ? 1 : Options.Opacity / 100d;
        var capsule = _mode == Mode.Capsule && _overlay == Overlay.None;
        var width = _overlay != Overlay.None ? (Compact ? 360 : 400) : _mode == Mode.Panel ? 464 : 336;
        Shell.Width = capsule ? double.NaN : Math.Min(width, maxWidth);
        Shell.MaxWidth = maxWidth;
        Shell.MaxHeight = maxHeight;
        Viewport.MaxHeight = Math.Max(1, maxHeight - 2);
        Shell.Measure(new Windows.Foundation.Size(maxWidth, maxHeight));
        Zoom.Width = Shell.DesiredSize.Width * scale;
        Zoom.Height = Shell.DesiredSize.Height * scale;
        var (x, y, w, h) = IslandLayout.Place(work.Left, work.Top, work.Width, work.Height,
            _dpi, Zoom.Width, Zoom.Height);
        TransparentWindowSurface.Corners[Handle] = Math.Min(Math.Min(w,h)/2, (int)(24 * unit));
        if (!Native.SetWindowPos(Handle, Native.HWND_TOPMOST, x, y, w, h, Native.SWP_NOACTIVATE))
            throw new InvalidOperationException("无法定位桌面岛");
    }

    internal void Present()
    {
        _shown = true;
        if (_overlay == Overlay.Low) Dismiss();
        else Draw(false);
        if (_closed) return;
        AppWindow.Show(false);
#if DEBUG
        Log.Info($"Island HWND={Handle.ToInt64()} visible={AppWindow.IsVisible} size={AppWindow.Size.Width}x{AppWindow.Size.Height}");
#endif
    }

    internal void Suspend()
    {
        _shown = false;
        StopSystem();
        _hover.Stop();
        _expire.Stop();
        _inside = false;
        if (_keyboard) SetKeyboard(false);
        if (_overlay == Overlay.Update && Compact)
        {
            _overlay = Overlay.None;
            _owner.Updates.Defer();
        }
        else if (Compact) Dismiss();
        AppWindow.Hide();
    }

    internal void Shutdown()
    {
        _closed = true;
        StopSystem();
        if (_overlay == Overlay.Update) _owner.Updates.Later();
        _hover?.Stop();
        _expire?.Stop();
        TransparentWindowSurface.LayoutChanged.TryRemove(Handle, out _);
        TransparentWindowSurface.Corners.TryRemove(Handle, out _);
        if (Root.XamlRoot is { } root) root.Changed -= ScaleChanged;
        Close();
    }

    private void Pointer(bool inside)
    {
        _inside = inside;
        _hover.Stop();
        if (_overlay != Overlay.None)
        {
            if (Compact)
            {
                if (inside || _keyboard) Pause();
                else Arm();
            }
            return;
        }
        int delay = IslandLayout.PointerDelay(inside, Options.Hover, _mode == Mode.Capsule, _pinned, _keyboard);
        if (delay > 0)
        {
            _hover.Interval = TimeSpan.FromMilliseconds(delay);
            _hover.Start();
        }
    }

    private void Pause()
    {
        _expire.Stop();
        _clock.Pause(Environment.TickCount64);
    }

    private void Arm()
    {
        long now = Environment.TickCount64;
        _clock.Resume(now);
        _expire.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _clock.Remaining(now)));
        _expire.Start();
    }

    private void Open(Mode mode, int tab = 0)
    {
        _hover.Stop();
        _mode = mode;
        _tab = tab;
        Draw();
    }

    internal void Refresh(DeviceStatus[] devices)
    {
        bool changed = !_devices.Select(d => d.Id).SequenceEqual(devices.Select(d => d.Id));
        _devices = devices;
        if (_selected != null)
        {
            _selected = devices.FirstOrDefault(d => NotificationPolicy.SameBody(_selected!, d));
            if (_selected == null)
            {
                changed = true;
                if (_mode == Mode.QuickDevice) { _mode = Mode.Panel; _tab = 1; }
            }
        }
        if (!_shown) return;
        if (_overlay == Overlay.Low)
        {
            var current = _low.Select(_owner.CurrentLow).OfType<DeviceStatus>().OrderBy(d => d.BatteryPercent).ToArray();
            if (current.Length == 0) { Dismiss(); return; }
            if (current.Length != _low.Length || current[0].BatteryPercent != _low[0].BatteryPercent ||
                current[0].Id != _low[0].Id) { _low = current; Draw(false); }
        }
        else if (_overlay == Overlay.None)
        {
            if (changed) Draw(false);
            else foreach (var refresh in _refresh) refresh();
        }
    }

    internal bool ShowLow(DeviceStatus[] low)
    {
        if (_overlay == Overlay.Update && !Compact) return false;
        if (_overlay == Overlay.Update) _owner.Updates.Defer();
        _low = low.Concat(_low.Select(_owner.CurrentLow).OfType<DeviceStatus>()).DistinctBy(d => d.Id).OrderBy(d => d.BatteryPercent).ToArray();
        Show(Overlay.Low);
        return !_closed;
    }

    internal bool ShowUpdate()
    {
        if (_overlay == Overlay.Low) { _owner.Updates.Defer(); return true; }
        Show(Overlay.Update);
        return !_closed;
    }

    private void Show(Overlay overlay)
    {
        _hover.Stop();
        _expire.Stop();
        _overlay = overlay;
        Draw();
        if (!Compact) return;
        _clock.Start(Environment.TickCount64, Options.Seconds);
        if (_inside || _keyboard) Pause();
        else Arm();
    }

    internal void UpdateChanged()
    {
        if (_overlay != Overlay.Update) return;
        if (_owner.Updates.Stage == UpdateStage.Downloading && _progress != null) PaintProgress();
        else Show(Overlay.Update);
    }

    internal void ClearUpdate()
    {
        if (_overlay == Overlay.Update) Dismiss();
    }

    private void Dismiss()
    {
        _expire.Stop();
        if (_overlay == Overlay.Update) _owner.Updates.Later();
        _low = [];
        _overlay = Overlay.None;
        if (_shown) { Draw(); _owner.Updates.Resume(); }
    }

    internal void ApplyAppearance()
    {
        Root.RequestedTheme = (ElementTheme)Options.Theme;
        Draw(false);
    }

    private void Draw(bool animate = true)
    {
        if (!_shown || _closed) return;
        try
        {
            Render();
            WatchSystem();
            Reflow();
            if (_keyboard)
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_closed && _keyboard && _shown)
                        (FocusManager.FindFirstFocusableElement(Body) as UIElement)?.Focus(FocusState.Keyboard);
                });
            if (!animate || Options.ReduceMotion || !_ui.AnimationsEnabled) return;
            var visual = ElementCompositionPreview.GetElementVisual(Body);
            var compositor = visual.Compositor;
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0.35f);
            fade.InsertKeyFrame(1, 1, compositor.CreateCubicBezierEasingFunction(new(.4f,0), new(.2f,1)));
            fade.Duration = TimeSpan.FromMilliseconds(220);
            visual.StartAnimation("Opacity", fade);
        }
        catch (Exception ex) { _owner.Fail(ex); }
    }
}
