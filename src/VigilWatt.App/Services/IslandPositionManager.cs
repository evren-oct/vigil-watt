using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 管理灵动岛的显示器选择、自由拖动、吸附、动态展开和位置持久化。
/// 2026/12/30 20:26:24 20211
/// </summary>
internal sealed class IslandPositionManager
{
    private const double DefaultWidthDip = 214;
    private const double DefaultHeightDip = 48;
    private readonly AppServices _app;
    private readonly IntPtr _hwnd;
    private MonitorScreen? _screen;
    private IslandSnapAnchor _anchor = IslandSnapAnchor.Top;
    private bool _docked;
    private bool? _lastDocked;
    private double _offsetX;
    private double _offsetY = 8;
    private double _baseWidthDip = DefaultWidthDip;
    private double _baseHeightDip = DefaultHeightDip;
    private int _baseScale = 100;
    private string _lastFallback = "";
    private DragState? _drag;
    private bool _loaded;
    private IslandPositionMode _lastMode;
    private IslandFixedPosition _lastFixed;
    private IslandSnapAnchor _lastAnchor;
    private double _lastX, _lastY;
    private string _lastScreen = "";
    private bool _lastRemember;

    internal sealed class DragState
    {
        public Native.POINT Pointer;
        public IslandRect Visible;
        public IslandRect Base;
        public MonitorScreen Screen;
        public IReadOnlyList<MonitorScreen> Screens = [];
        public double Dpi;
        public IslandSnapAnchor Anchor;
        public double OffsetX;
        public double OffsetY;
        public bool Exceeded;
        public IslandRect CandidateVisible;
        public IslandRect CandidateBase;
    }

    internal readonly record struct DragResult(
        bool RolledBack, string Error, IslandRect RestoreRect);

    internal IslandPositionManager(AppServices app, IntPtr hwnd)
    {
        _app = app;
        _hwnd = hwnd;
    }

    private IslandOptions Options => _app.Settings.Island;
    internal MonitorScreen Screen => _screen ?? throw new InvalidOperationException(Strings.Current.Get("S_5c9b93de3b"));
    internal bool Docked => _docked && Options.SnapEdges && Options.PositionMode == IslandPositionMode.Free;

    internal IslandRect DockRect(IslandRect visible, double dpi, bool hidden) =>
        IslandLayout.DockRect(ToIslandRect(Screen.WorkArea), visible, _anchor, dpi, hidden);

    internal bool ResolveScreen()
    {
        if (_drag != null) return false;
        var screens = MonitorCatalog.AllScreens();
        var target = MonitorSelection.Resolve(screens, Options.Screen, out string note)
            ?? throw new InvalidOperationException(Strings.Current.Get("S_5c9b93de3b"));
        bool changed = _screen is not { } previous || !SameScreen(previous, target);
        if (note != _lastFallback)
        {
            _lastFallback = note;
            if (note.Length > 0) Log.Info("灵动岛：" + note);
        }
        if (!changed) return false;
        _screen = target;
        ReloadFromOptions(force: true);
        return true;
    }

    internal void ReloadFromOptions(bool force = false)
    {
        var options = Options.Normalize();
        bool positionChanged = !_loaded || _lastMode != options.PositionMode ||
            _lastFixed != options.FixedPosition || _lastAnchor != options.Anchor || _lastDocked != options.EdgeDocked ||
            Math.Abs(_lastX - options.PositionX) > 0.001 ||
            Math.Abs(_lastY - options.PositionY) > 0.001 ||
            !_lastScreen.Equals(options.Screen, StringComparison.OrdinalIgnoreCase);
        bool rememberEnabled = !_lastRemember && options.RememberPosition;
        if (force || positionChanged || rememberEnabled)
        {
            if (options.PositionMode == IslandPositionMode.Free && options.RememberPosition)
            {
                _anchor = options.Anchor;
                _docked = IslandLayout.IsDocked(options with { SnapEdges = true });
                _offsetX = options.PositionX;
                _offsetY = options.PositionY;
            }
            else
            {
                _anchor = IslandSnapAnchor.Top;
                _docked = false;
                _offsetX = 0;
                _offsetY = options.EdgeGap;
            }
        }
        _loaded = true;
        _lastMode = options.PositionMode;
        _lastFixed = options.FixedPosition;
        _lastAnchor = options.Anchor;
        _lastDocked = options.EdgeDocked;
        _lastX = options.PositionX;
        _lastY = options.PositionY;
        _lastScreen = options.Screen;
        _lastRemember = options.RememberPosition;
    }

    internal void SetBaseSize(int width, int height, double dpi)
    {
        double scale = dpi > 0 ? dpi : 1;
        _baseWidthDip = Math.Max(1, width / scale);
        _baseHeightDip = Math.Max(1, height / scale);
        _baseScale = Math.Max(1, Options.Scale);
    }

    internal IslandRect BaseRect(double dpi)
    {
        var options = RuntimeOptions();
        double scaleRatio = options.Scale / (double)_baseScale;
        int width = Round(_baseWidthDip * scaleRatio * dpi);
        int height = Round(_baseHeightDip * scaleRatio * dpi);
        return IslandLayout.Place(ToIslandRect(Screen.WorkArea), width, height, dpi, options);
    }

    internal IslandRect Expand(IslandRect baseRect, int width, int height, double dpi) =>
        IslandLayout.Expand(ToIslandRect(Screen.WorkArea), baseRect, width, height, dpi, RuntimeOptions());

    internal (int Width, int Height) Available(IslandRect baseRect, double dpi) =>
        IslandLayout.AvailableSize(ToIslandRect(Screen.WorkArea), baseRect, dpi, RuntimeOptions());

    internal bool BeginDrag(Native.POINT pointer, IslandRect visible, IslandRect baseRect, double dpi)
    {
        if (_drag != null || !IslandLayout.CanDrag(Options)) return false;
        _drag = new DragState
        {
            Pointer = pointer,
            Visible = visible,
            Base = baseRect,
            Screen = Screen,
            Screens = MonitorCatalog.AllScreens(),
            Dpi = dpi,
            Anchor = _anchor,
            OffsetX = _offsetX,
            OffsetY = _offsetY,
            CandidateVisible = visible,
            CandidateBase = baseRect
        };
        return true;
    }

    internal bool UpdateDrag(Native.POINT pointer, out IslandRect rect)
    {
        rect = default;
        if (_drag is not { } drag || !ThresholdExceeded(drag, pointer)) return false;
        drag.Exceeded = true;
        int dx = pointer.X - drag.Pointer.X;
        int dy = pointer.Y - drag.Pointer.Y;
        MoveCandidate(drag, dx, dy, previewSnap: true);
        rect = drag.CandidateVisible;
        Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, rect.X, rect.Y,
            rect.Width, rect.Height, Native.SWP_NOACTIVATE);
        return true;
    }

    internal bool IsDragThresholdExceeded(Native.POINT pointer) =>
        _drag is { } drag && ThresholdExceeded(drag, pointer);

    internal DragResult EndDrag(Native.POINT pointer)
    {
        if (_drag is not { } drag || !drag.Exceeded)
            return new DragResult(false, "", default);
        MoveCandidate(drag, pointer.X - drag.Pointer.X, pointer.Y - drag.Pointer.Y);
        var screens = MonitorCatalog.AllScreens();
        var target = Options.CrossMonitor
            ? TargetScreen(screens, drag.CandidateVisible, pointer, drag.Screen)
            : FindSameScreen(screens, drag.Screen.Id) ?? drag.Screen;
        var work = ToIslandRect(target.WorkArea);
        var snapped = IslandLayout.Snap(drag.CandidateVisible, work, target.Dpi,
            Options.SnapEdges, Options.SnapDistance, Options.EdgeGap,
            pointer: new IslandPoint(pointer.X, pointer.Y));
        Log.Debug($"Island 拖动结束：pointer=({pointer.X},{pointer.Y}) candidate={drag.CandidateVisible} " +
            $"work={work} snapped={snapped.Rect} anchor={snapped.Anchor}");
        var visible = IslandLayout.ClampToWork(snapped.Rect, work);
        var anchor = Options.SnapEdges ? snapped.Anchor : IslandSnapAnchor.None;
        IslandRect adjustedBase;
        if (anchor == IslandSnapAnchor.None)
        {
            int appliedX = visible.X - drag.CandidateVisible.X;
            int appliedY = visible.Y - drag.CandidateVisible.Y;
            adjustedBase = new IslandRect(drag.CandidateBase.X + appliedX, drag.CandidateBase.Y + appliedY,
                drag.CandidateBase.Width, drag.CandidateBase.Height);
        }
        else
        {
            adjustedBase = IslandLayout.BaseForVisible(visible, drag.Base.Width, drag.Base.Height,
                anchor, Options);
        }
        var placement = IslandLayout.Capture(work, adjustedBase, anchor, target.Dpi);
        if (Options.RememberPosition && _lastFallback.Length == 0)
        {
            bool saved = _app.Settings.TryPatch(current =>
            {
                if (current.Island.PositionMode != IslandPositionMode.Free ||
                    !current.Island.RememberPosition) return;
                current.Island = current.Island with
                {
                    Screen = target.Id,
                    ScreenLabel = target.Label,
                    Anchor = placement.Anchor,
                    EdgeDocked = placement.Anchor != IslandSnapAnchor.None,
                    PositionX = placement.OffsetX,
                    PositionY = placement.OffsetY
                };
            });
            if (!saved)
            {
                var restore = drag.Visible;
                _screen = drag.Screen;
                _anchor = drag.Anchor;
                _offsetX = drag.OffsetX;
                _offsetY = drag.OffsetY;
                _drag = null;
                return new DragResult(true, AppSettings.LastSaveError, restore);
            }
        }
        _screen = target;
        _anchor = placement.Anchor;
        _docked = placement.Anchor != IslandSnapAnchor.None;
        _offsetX = placement.OffsetX;
        _offsetY = placement.OffsetY;
        _drag = null;
        return new DragResult(false, "", visible);
    }

    internal IslandRect CancelDrag()
    {
        if (_drag is not { } drag) return default;
        _drag = null;
        _screen = drag.Screen;
        _anchor = drag.Anchor;
        _offsetX = drag.OffsetX;
        _offsetY = drag.OffsetY;
        return drag.Visible;
    }

    private IslandOptions RuntimeOptions()
    {
        var options = Options;
        return options.PositionMode == IslandPositionMode.Fixed
            ? options with { Anchor = FixedAnchor(options.FixedPosition) }
            : options with { Anchor = _anchor, PositionX = _offsetX, PositionY = _offsetY };
    }

    private static IslandSnapAnchor FixedAnchor(IslandFixedPosition position) => position switch
    {
        IslandFixedPosition.TopLeft => IslandSnapAnchor.Top | IslandSnapAnchor.Left,
        IslandFixedPosition.Top => IslandSnapAnchor.Top,
        IslandFixedPosition.TopRight => IslandSnapAnchor.Top | IslandSnapAnchor.Right,
        IslandFixedPosition.Left => IslandSnapAnchor.Left,
        IslandFixedPosition.Right => IslandSnapAnchor.Right,
        IslandFixedPosition.BottomLeft => IslandSnapAnchor.Bottom | IslandSnapAnchor.Left,
        IslandFixedPosition.Bottom => IslandSnapAnchor.Bottom,
        IslandFixedPosition.BottomRight => IslandSnapAnchor.Bottom | IslandSnapAnchor.Right,
        _ => IslandSnapAnchor.None
    };

    private bool ThresholdExceeded(DragState drag, Native.POINT pointer)
    {
        if (drag.Exceeded) return true;
        int dx = pointer.X - drag.Pointer.X;
        int dy = pointer.Y - drag.Pointer.Y;
        int threshold = Math.Max(1, Round(Options.DragThreshold * drag.Dpi));
        return dx * dx + dy * dy >= threshold * threshold;
    }

    private void MoveCandidate(DragState drag, int dx, int dy, bool previewSnap = false)
    {
        var visible = new IslandRect(drag.Visible.X + dx, drag.Visible.Y + dy,
            drag.Visible.Width, drag.Visible.Height);
        if (!Options.CrossMonitor)
            visible = IslandLayout.ClampToWork(visible, ToIslandRect(drag.Screen.WorkArea));
        if (previewSnap && Options.SnapEdges)
        {
            var pointer = new Native.POINT { X = drag.Pointer.X + dx, Y = drag.Pointer.Y + dy };
            var target = Options.CrossMonitor
                ? TargetScreen(drag.Screens, visible, pointer, drag.Screen)
                : drag.Screen;
            var work = ToIslandRect(target.WorkArea);
            var snap = IslandLayout.Snap(visible, work, target.Dpi,
                true, Options.SnapDistance, Options.EdgeGap, clampToWork: false,
                pointer: new IslandPoint(pointer.X, pointer.Y));
            visible = IslandLayout.DockRect(work, snap.Rect, snap.Anchor, target.Dpi, false);
        }
        int appliedX = visible.X - drag.Visible.X;
        int appliedY = visible.Y - drag.Visible.Y;
        drag.CandidateVisible = visible;
        drag.CandidateBase = new IslandRect(drag.Base.X + appliedX, drag.Base.Y + appliedY,
            drag.Base.Width, drag.Base.Height);
    }

    private static MonitorScreen TargetScreen(IReadOnlyList<MonitorScreen> screens,
        IslandRect rect, Native.POINT pointer, MonitorScreen fallback)
    {
        foreach (var screen in screens)
            if (Contains(screen.Bounds, pointer.X, pointer.Y)) return screen;
        int centerX = rect.X + rect.Width / 2;
        int centerY = rect.Y + rect.Height / 2;
        foreach (var screen in screens)
            if (Contains(screen.Bounds, centerX, centerY)) return screen;
        MonitorScreen? best = null;
        long bestArea = 0;
        foreach (var screen in screens)
        {
            long area = IntersectionArea(rect, screen.Bounds);
            if (area > bestArea)
            {
                bestArea = area;
                best = screen;
            }
        }
        return best ?? FindSameScreen(screens, fallback.Id) ?? fallback;
    }

    private static MonitorScreen? FindSameScreen(IReadOnlyList<MonitorScreen> screens, string id)
    {
        foreach (var screen in screens)
            if (screen.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return screen;
        return null;
    }

    private static bool Contains(PixelRect rect, int x, int y) =>
        x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;

    private static IslandRect ToIslandRect(PixelRect rect) =>
        new(rect.Left, rect.Top, rect.Width, rect.Height);

    private static long IntersectionArea(IslandRect a, PixelRect b)
    {
        int left = Math.Max(a.X, b.Left);
        int top = Math.Max(a.Y, b.Top);
        int right = Math.Min(a.Right, b.Right);
        int bottom = Math.Min(a.Bottom, b.Bottom);
        return right > left && bottom > top ? (long)(right - left) * (bottom - top) : 0;
    }

    private static bool SameScreen(MonitorScreen a, MonitorScreen b) =>
        a.Id.Equals(b.Id, StringComparison.OrdinalIgnoreCase) &&
        a.Bounds == b.Bounds && a.WorkArea == b.WorkArea &&
        Math.Abs(a.Dpi - b.Dpi) < 0.001;

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
