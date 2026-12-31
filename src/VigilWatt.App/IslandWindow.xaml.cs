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
    private bool _dragging, _suppressClick;
    private bool _edgeHidden;
    private Mode _hoverMode = Mode.Panel;
    private string? _hoverDevice;
    private DispatcherQueueTimer _rotation = null!;
    private int _rotationIndex, _extra;
    private string[] _visibleIds = [];

    private void HoverTarget(Button button, Mode mode, string? id = null)
    {
        button.PointerEntered += (_, _) =>
        {
            _hoverMode = mode;
            _hoverDevice = id;
            Pointer(true);
        };
        button.PointerExited += (_, _) => { _hoverMode = Mode.Panel; _hoverDevice = null; };
    }
    private IslandController _owner = null!;
    private IslandOptions Options => _owner.Options;
    private readonly UISettings _ui = new();
    private readonly AccessibilitySettings _access = new();
    private DispatcherQueueTimer _hover = null!, _expire = null!, _noticeTimer = null!;
    private readonly NotificationClock _clock = new();
    private IslandPositionManager _positions = null!;
    private IslandRect _baseRect, _windowRect;
    private double _dpi = 1;
    private uint? _dragPointerId;
    private string _positionNotice = "";
    private DeviceStatus[]? _deferredLow;
    private bool _deferredUpdate;
    internal nint Handle { get; private set; }
    internal MonitorScreen Screen => _positions.Screen;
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
        _positions = new IslandPositionManager(App.Services, Handle);
        _positions.ResolveScreen();
        SetKeyboard(false);
        TransparentWindowSurface.Apply(this);
        Shell.SizeChanged += (_, e) =>
        {
            if (!_closed && _shown && e.NewSize.Width > 0 &&
                (Math.Abs(e.NewSize.Width * Options.Scale / 100 - Zoom.Width) > 0.5 ||
                 Math.Abs(e.NewSize.Height * Options.Scale / 100 - Zoom.Height) > 0.5))
                DispatcherQueue.TryEnqueue(() => { if (!_closed && _shown) Reflow(); });
        };
        Root.RequestedTheme = (ElementTheme)Options.Theme;
        var logo = Logo();
        logo.Width = logo.Height = 16;
        EdgeHandle.Child = logo;
        _rotation = DispatcherQueue.CreateTimer();
        _rotation.Tick += (_, _) =>
        {
            if (!_shown || _closed || _edgeHidden || _inside || _keyboard || _dragPointerId != null ||
                _mode != Mode.Capsule || _overlay != Overlay.None) return;
            _rotationIndex = (_rotationIndex + 1) % Math.Max(1, _devices.Count(d => d.IsOnline));
            Draw(false);
        };
        _hover = DispatcherQueue.CreateTimer();
        _hover.IsRepeating = false;
        _hover.Tick += (_, _) =>
        {
            if (_closed || !_shown || _overlay != Overlay.None || _dragPointerId != null) return;
            if (_keyboard || _pinned) return;
            if (_inside && _edgeHidden)
            {
                Open(Mode.Capsule);
                Pointer(_inside);
            }
            else if (_inside && Options.Hover && _mode == Mode.Capsule)
            {
                _selected = _devices.FirstOrDefault(d => d.Id == _hoverDevice);
                Open(_hoverMode);
            }
            else if (!_inside)
                Open(Mode.Capsule, hideAtEdge: _mode == Mode.Capsule && CanHide);
        };
        _expire = DispatcherQueue.CreateTimer();
        _expire.IsRepeating = false;
        _expire.Tick += (_, _) => { if (Compact && !_inside && !_keyboard) Dismiss(); };
        _noticeTimer = DispatcherQueue.CreateTimer();
        _noticeTimer.IsRepeating = false;
        _noticeTimer.Interval = TimeSpan.FromSeconds(8);
        _noticeTimer.Tick += NoticeExpired;
        Root.AddHandler(UIElement.PointerPressedEvent,
            new PointerEventHandler(RootPointerPressed), true);
        Root.AddHandler(UIElement.PointerMovedEvent,
            new PointerEventHandler(RootPointerMoved), true);
        Root.AddHandler(UIElement.PointerReleasedEvent,
            new PointerEventHandler(RootPointerReleased), true);
        Root.AddHandler(UIElement.PointerCaptureLostEvent,
            new PointerEventHandler(RootPointerCaptureLost), true);
        Root.AddHandler(UIElement.PointerCanceledEvent,
            new PointerEventHandler(RootPointerCanceled), true);
        Root.PointerEntered += (_, _) => Pointer(true);
        Root.PointerExited += (_, _) =>
        {
            Pointer(false);
            if (_dragPointerId != null && !_dragging) CancelDragIfAny();
        };
        Root.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            if (_dragPointerId != null)
            {
                CancelDragIfAny();
                return;
            }
            SetKeyboard(false);
            if (_overlay != Overlay.None) Dismiss();
            else { _pinned = false; Open(Mode.Capsule); }
        };
        Activated += (_, e) =>
        {
            if (!_closed && _dragPointerId != null &&
                e.WindowActivationState == WindowActivationState.Deactivated)
                CancelDragIfAny();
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
            CancelDragIfAny();
            DispatcherQueue.TryEnqueue(() => { if (!_closed) _owner.Toggle(); });
        };
    }

    private void ScaleChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (!_closed && !_dragging && Math.Abs(_dpi - sender.RasterizationScale) > .001) Reflow();
    }

    private void SetKeyboard(bool on)
    {
        _keyboard = on;
        // 只让合成器提交岛的像素，避免圆角外露出 Win32 重定向位图的矩形底色。
        const long WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
        long style = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64()
            | Native.WS_EX_TOOLWINDOW | WS_EX_NOREDIRECTIONBITMAP;
        Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, (nint)(on
            ? style & ~Native.WS_EX_NOACTIVATE : style | Native.WS_EX_NOACTIVATE));
    }

    internal void EnterKeyboard()
    {
        CancelDragIfAny();
        _hover.Stop();
        SetKeyboard(true);
        Pause();
        if (_overlay == Overlay.None) Open(Mode.Panel);
        Activate();
        Native.SetForegroundWindow(Handle);
        (FocusManager.FindFirstFocusableElement(Body) as UIElement)?.Focus(FocusState.Keyboard);
    }

    internal bool ResolveScreen(bool force = false)
    {
        if (_dragging || (!force && !_dirty)) return false;
        _dirty = false;
        return _positions.ResolveScreen();
    }

    internal void Reflow()
    {
        if (_closed || !_shown || _dragging) return;
        _dpi = Root.XamlRoot?.RasterizationScale ?? Math.Max(1, Native.GetDpiForWindow(Handle) / 96d);
        _positions.ReloadFromOptions();
        var scale = Options.Scale / 100d;
        var unit = scale * _dpi;
        var baseForLimits = _positions.BaseRect(_dpi);
        var available = _positions.Available(baseForLimits, _dpi);
        var maxWidth = Math.Max(1, available.Width / unit);
        var maxHeight = Math.Max(1, available.Height / unit);
        Material.Opacity = _access.HighContrast || !_ui.AdvancedEffectsEnabled ||
            !WidgetCompat.SupportsDwmRoundedCorner(Environment.OSVersion.Version.Build) ? 1 : Options.Opacity / 100d;
        var capsule = _mode == Mode.Capsule && _overlay == Overlay.None;
        var panel = _mode == Mode.Panel && _overlay == Overlay.None;
        bool shadow = panel && !_access.HighContrast && _ui.AdvancedEffectsEnabled;
        PanelShadow.Visibility = shadow ? Visibility.Visible : Visibility.Collapsed;
        Surface.Margin = shadow ? new Thickness(3, 1, 3, 5) : new Thickness(0);
        if (panel) maxHeight = Math.Min(maxHeight, 530);
        var width = _overlay != Overlay.None ? (Compact ? 360 : 400) : _mode == Mode.Panel ? 464 : 336;
        Shell.Width = capsule ? double.NaN : Math.Min(width, maxWidth);
        Shell.MaxWidth = maxWidth;
        Shell.MaxHeight = maxHeight;
        Viewport.MaxHeight = Math.Max(1, maxHeight - (shadow ? 8 : 2));
        Shell.Measure(new Windows.Foundation.Size(maxWidth, maxHeight));
        Zoom.Width = Shell.DesiredSize.Width * scale;
        Zoom.Height = Shell.DesiredSize.Height * scale;
        int widthPx = Math.Clamp((int)Math.Ceiling(Zoom.Width * _dpi), 1, available.Width);
        int heightPx = Math.Clamp((int)Math.Ceiling(Zoom.Height * _dpi), 1, available.Height);
        if (capsule) _positions.SetBaseSize(widthPx, heightPx, _dpi);
        _baseRect = _positions.BaseRect(_dpi);
        _windowRect = capsule ? _baseRect : _positions.Expand(_baseRect, widthPx, heightPx, _dpi);
        bool docked = _positions.Docked && _overlay == Overlay.None;
        _edgeHidden &= CanHide && capsule && !_keyboard && !_pinned;
        Zoom.Opacity = _edgeHidden ? 0 : 1;
        Zoom.IsHitTestVisible = !_edgeHidden;
        EdgeHandle.Visibility = _edgeHidden ? Visibility.Visible : Visibility.Collapsed;
        EdgeHandle.Opacity = Options.HideStyle == IslandHideStyle.Invisible ? 0 : 1;
        EdgeHandle.Child.Visibility = Options.HideStyle == IslandHideStyle.Brand ? Visibility.Visible : Visibility.Collapsed;
        if (docked)
        {
            // 保留屏幕边缘的命中区域，避免展开时指针落入圆角或边距后立即触发收起。
            _windowRect = _positions.DockRect(_windowRect, _dpi, _edgeHidden);
            TransparentWindowSurface.Corners.TryRemove(Handle, out _);
        }
        else UpdateCornerRegion(_windowRect, _dpi);
        if (!Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _windowRect.X, _windowRect.Y,
            _windowRect.Width, _windowRect.Height, Native.SWP_NOACTIVATE))
            throw new InvalidOperationException("无法定位桌面岛");
    }

    private void UpdateCornerRegion(IslandRect rect, double dpi)
    {
        double radius = 24 * Options.Scale / 100d * dpi;
        TransparentWindowSurface.Corners[Handle] = Math.Min(
            Math.Min(rect.Width, rect.Height) / 2, (int)Math.Ceiling(radius));
    }

    internal void Present()
    {
        _shown = true;
        if (_overlay == Overlay.Low) Dismiss();
        else Draw(false);
        if (_closed) return;
        AppWindow.Show(false);
        TransparentWindowSurface.ClearContentIslandBackground(this);
#if DEBUG
        Log.Info($"Island HWND={Handle.ToInt64()} visible={AppWindow.IsVisible} size={AppWindow.Size.Width}x{AppWindow.Size.Height}");
#endif
    }

    internal void Suspend()
    {
        CancelDragIfAny();
        _shown = false;
        _rotation?.Stop();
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
        _dragPointerId = null;
        _dragging = false;
        _positions.CancelDrag();
        _deferredLow = null;
        _deferredUpdate = false;
        _positionNotice = "";
        Root.ReleasePointerCaptures();
        _closed = true;
        _rotation?.Stop();
        StopSystem();
        if (_overlay == Overlay.Update) _owner.Updates.Later();
        _hover?.Stop();
        _expire?.Stop();
        _noticeTimer?.Stop();
        if (_noticeTimer != null) _noticeTimer.Tick -= NoticeExpired;
        TransparentWindowSurface.LayoutChanged.TryRemove(Handle, out _);
        TransparentWindowSurface.Corners.TryRemove(Handle, out _);
        if (Root.XamlRoot is { } root) root.Changed -= ScaleChanged;
        Close();
    }

    private bool CanHide => Options.AutoHide && _positions.Docked && _positionNotice.Length == 0;

    private void Pointer(bool inside)
    {
        _inside = inside;
        if (_dragging) return;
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
        if (_pinned || _keyboard) return;
        int delay = _edgeHidden ? (inside ? Options.WakeMs : 0)
            : inside ? (Options.Hover && _mode == Mode.Capsule ? Options.HoverMs : 0)
            : _mode != Mode.Capsule ? Options.CollapseMs : CanHide ? Options.HideMs : 0;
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

    private void Open(Mode mode, int tab = 0, bool hideAtEdge = false)
    {
        if (_dragging) return;
        _hover.Stop();
        _edgeHidden = hideAtEdge;
        if (mode == Mode.Capsule) _selected = null;
        _mode = mode;
        _tab = tab;
        Draw();
    }

    internal void Refresh(DeviceStatus[] devices)
    {
        bool changed = !_devices.Select(d => d.Id).SequenceEqual(devices.Select(d => d.Id));
        _devices = devices;
        if (_mode == Mode.Capsule && _overlay == Overlay.None && !_edgeHidden)
        {
            var ids = Options.CapsuleIds(devices, _rotationIndex, out int extra);
            changed |= extra != _extra || !_visibleIds.SequenceEqual(ids);
        }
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
        if (_dragging) return;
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
        if (_dragging)
        {
            _deferredLow = low;
            return true;
        }
        if (_overlay == Overlay.Update && !Compact) return false;
        if (_overlay == Overlay.Update) _owner.Updates.Defer();
        _low = low.Concat(_low.Select(_owner.CurrentLow).OfType<DeviceStatus>()).DistinctBy(d => d.Id).OrderBy(d => d.BatteryPercent).ToArray();
        Show(Overlay.Low);
        return !_closed;
    }

    internal bool ShowUpdate()
    {
        if (_dragging)
        {
            _deferredUpdate = true;
            return true;
        }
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
        if (_dragging)
        {
            _deferredUpdate = true;
            return;
        }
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
        _rotationIndex = 0;
        _hover.Stop();
        Draw(false);
    }

    private void Draw(bool animate = true)
    {
        if (!_shown || _closed) return;
        try
        {
            Render();
            Reflow();
            WatchSystem();
            _rotation.Stop();
            if (!_edgeHidden && _mode == Mode.Capsule && _overlay == Overlay.None &&
                !Options.Mini && Options.DeviceMode == IslandDeviceMode.Rotate &&
                Options.Components.Contains("device") && _devices.Count(d => d.IsOnline) > 1)
            {
                _rotation.Interval = TimeSpan.FromSeconds(Options.RotateSeconds);
                _rotation.Start();
            }
            if (_positions.Docked && !_edgeHidden && !_inside && !_hover.IsRunning &&
                _overlay == Overlay.None && !_dragging && _positionNotice.Length == 0)
                Pointer(false);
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

    private void RootPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_closed || _dragPointerId != null) return;
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed) return;
        if (!_positions.BeginDrag(Native.GetCursorPos(), _windowRect, _baseRect, _dpi)) return;
        _dragPointerId = e.Pointer.PointerId;
    }

    private void RootPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId) return;
        if (!e.GetCurrentPoint(Root).Properties.IsLeftButtonPressed)
        {
            CancelDragIfAny();
            return;
        }
        var cursor = Native.GetCursorPos();
        if (!_dragging)
        {
            if (!_positions.IsDragThresholdExceeded(cursor)) return;
            if (!Root.CapturePointer(e.Pointer))
            {
                CancelDragIfAny();
                return;
            }
            _dragging = true;
            _suppressClick = true;
            _hover.Stop();
            _expire.Stop();
            _clock.Pause(Environment.TickCount64);
        }
        if (!_positions.UpdateDrag(cursor, out var rect)) return;
        UpdateCornerRegion(rect, Native.GetDpiForWindow(Handle) / 96d);
        e.Handled = true;
    }

    private void RootPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId) return;
        bool wasDragging = _dragging;
        _dragPointerId = null;
        _dragging = false;
        if (!wasDragging)
        {
            _positions.CancelDrag();
            return;
        }
        var result = _positions.EndDrag(Native.GetCursorPos());
        Root.ReleasePointerCapture(e.Pointer);
        e.Handled = true;
        if (result.RolledBack)
        {
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, result.RestoreRect.X,
                result.RestoreRect.Y, result.RestoreRect.Width, result.RestoreRect.Height,
                Native.SWP_NOACTIVATE);
            SetPositionNotice(result.Error);
        }
        Draw(false);
        FlushDeferredAfterDrag();
        ResetSuppressClick();
        // 拖动捕获期间的进入/离开事件可能早于松手后的窗口重排。
        var cursor = Native.GetCursorPos();
        Pointer(cursor.X >= _windowRect.X && cursor.X < _windowRect.Right &&
                cursor.Y >= _windowRect.Y && cursor.Y < _windowRect.Bottom);
    }

    private void RootPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId != e.Pointer.PointerId) return;
        bool wasDragging = _dragging;
        _dragPointerId = null;
        _dragging = false;
        _positions.CancelDrag();
        if (!wasDragging) return;
        e.Handled = true;
        _suppressClick = true;
        ResetSuppressClick();
        Draw(false);
        FlushDeferredAfterDrag();
        Pointer(_inside);
    }

    private void RootPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (_dragPointerId == e.Pointer.PointerId) CancelDragIfAny();
    }

    private void CancelDragIfAny()
    {
        if (_dragPointerId == null) return;
        bool wasDragging = _dragging;
        _dragPointerId = null;
        _dragging = false;
        _positions.CancelDrag();
        Root.ReleasePointerCaptures();
        _suppressClick = true;
        ResetSuppressClick();
        if (!wasDragging || _closed || !_shown) return;
        Draw(false);
        FlushDeferredAfterDrag();
        Pointer(_inside);
    }

    private void ResetSuppressClick() =>
        DispatcherQueue.TryEnqueue(() => _suppressClick = false);

    private void FlushDeferredAfterDrag()
    {
        if (_deferredLow is { } low)
        {
            _deferredLow = null;
            bool hadUpdate = _deferredUpdate;
            _deferredUpdate = false;
            if (hadUpdate) _owner.Updates.Defer();
            ShowLow(low);
            return;
        }
        if (!_deferredUpdate) return;
        _deferredUpdate = false;
        ShowUpdate();
    }

    private void SetPositionNotice(string error)
    {
        string detail = string.IsNullOrWhiteSpace(error) ? "" : $" {error.Trim()}";
        _positionNotice = "位置保存失败，已恢复拖动前的位置。" + detail;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void NoticeExpired(DispatcherQueueTimer sender, object args)
    {
        _positionNotice = "";
        if (!_closed && _shown && !_dragging) Draw(false);
    }
}
