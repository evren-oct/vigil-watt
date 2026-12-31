namespace VigilWatt.Core.Settings;

public enum IslandPositionMode
{
    Free = 0,
    Fixed = 1
}

public enum IslandFixedPosition
{
    TopLeft = 0,
    Top = 1,
    TopRight = 2,
    Left = 3,
    Center = 4,
    Right = 5,
    BottomLeft = 6,
    Bottom = 7,
    BottomRight = 8
}

[Flags]
public enum IslandSnapAnchor
{
    None = 0,
    Top = 1,
    Bottom = 2,
    Left = 4,
    Right = 8,
    TopLeft = Top | Left,
    TopRight = Top | Right,
    BottomLeft = Bottom | Left,
    BottomRight = Bottom | Right
}

public enum IslandExpandDirection
{
    Auto = 0,
    Down = 1,
    Up = 2,
    Right = 3,
    Left = 4
}

public readonly record struct IslandRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public readonly record struct IslandPoint(int X, int Y);

public readonly record struct IslandPlacement(
    IslandRect BaseRect, IslandSnapAnchor Anchor, double OffsetX, double OffsetY);

public readonly record struct IslandSnapResult(
    IslandRect Rect, IslandSnapAnchor Anchor, int DeltaX, int DeltaY);

/// <summary>
/// 功 能： 定义定位几何类型，并计算工作区定位、动态展开、边缘吸附和指针停留延迟。
/// 2026/12/29 23:44:09 agent
/// </summary>
public static class IslandLayout
{
    public static (int X, int Y, int Width, int Height) Place(int left, int top, int width, int height,
        double dpi, double contentWidth, double contentHeight)
    {
        int w = Math.Clamp((int)Math.Ceiling(contentWidth * dpi), 1, width);
        int h = Math.Clamp((int)Math.Ceiling(contentHeight * dpi), 1, height);
        var placed = Place(new IslandRect(left, top, width, height), w, h, dpi, new IslandOptions());
        return (placed.X, placed.Y, placed.Width, placed.Height);
    }

    public static IslandRect Place(IslandRect work, int width, int height, double dpi, IslandOptions options)
    {
        var normalized = options.Normalize();
        double scale = Dpi(dpi);
        int w = Math.Clamp(width, 1, Math.Max(1, work.Width));
        int h = Math.Clamp(height, 1, Math.Max(1, work.Height));
        if (normalized.PositionMode == IslandPositionMode.Fixed)
            return Fixed(work, w, h, scale, normalized.FixedPosition, normalized.EdgeGap);

        var anchor = normalized.Anchor;
        int x = (anchor & IslandSnapAnchor.Left) != 0
            ? work.X + Round(normalized.PositionX * scale)
            : (anchor & IslandSnapAnchor.Right) != 0
                ? work.Right - w - Round(normalized.PositionX * scale)
                : work.X + (work.Width - w) / 2 + Round(normalized.PositionX * scale);
        int y = (anchor & IslandSnapAnchor.Top) != 0
            ? work.Y + Round(normalized.PositionY * scale)
            : (anchor & IslandSnapAnchor.Bottom) != 0
                ? work.Bottom - h - Round(normalized.PositionY * scale)
                : work.Y + (work.Height - h) / 2 + Round(normalized.PositionY * scale);
        return new IslandRect(ClampStart(x, work.X, work.Width, w),
            ClampStart(y, work.Y, work.Height, h), w, h);
    }

    public static IslandRect Expand(IslandRect work, IslandRect baseRect, int width, int height,
        double dpi, IslandOptions options)
    {
        var normalized = options.Normalize();
        double scale = Dpi(dpi);
        int w = Math.Clamp(width, 1, Math.Max(1, work.Width));
        int h = Math.Clamp(height, 1, Math.Max(1, work.Height));
        var axes = Axes(work, baseRect, normalized);
        int x = axes.Horizontal switch
        {
            Axis.Start => baseRect.X,
            Axis.End => baseRect.Right - w,
            _ => baseRect.X + (baseRect.Width - w) / 2
        };
        int y = axes.Vertical switch
        {
            Axis.Start => baseRect.Y,
            Axis.End => baseRect.Bottom - h,
            _ => baseRect.Y + (baseRect.Height - h) / 2
        };
        return new IslandRect(ClampStart(x, work.X, work.Width, w),
            ClampStart(y, work.Y, work.Height, h), w, h);
    }

    public static (int Width, int Height) AvailableSize(IslandRect work, IslandRect baseRect,
        double dpi, IslandOptions options)
    {
        var normalized = options.Normalize();
        double scale = Dpi(dpi);
        int gap = Round(normalized.EdgeGap * scale);
        var axes = Axes(work, baseRect, normalized);
        int width = axes.Horizontal switch
        {
            Axis.Start => work.Right - baseRect.X - gap,
            Axis.End => baseRect.Right - work.X - gap,
            _ => work.Width - gap * 2
        };
        int height = axes.Vertical switch
        {
            Axis.Start => work.Bottom - baseRect.Y - gap,
            Axis.End => baseRect.Bottom - work.Y - gap,
            _ => work.Height - gap * 2
        };
        return (Math.Max(1, Math.Min(work.Width, width)),
            Math.Max(1, Math.Min(work.Height, height)));
    }

    public static IslandSnapResult Snap(IslandRect visible, IslandRect work, double dpi,
        bool enabled, double snapDistance, double edgeGap, bool clampToWork = true,
        IslandPoint? pointer = null)
    {
        if (!enabled) return new IslandSnapResult(visible, IslandSnapAnchor.None, 0, 0);
        double scale = Dpi(dpi);
        int threshold = Math.Max(0, Round(snapDistance * scale));
        int gap = Math.Max(0, Round(edgeGap * scale));
        int dx = 0, dy = 0;
        var anchor = IslandSnapAnchor.None;

        // 跨过边界后仍算贴边；完全移出目标屏的预览不能被旧屏拉回。
        bool overlaps = visible.X < work.Right && visible.Right > work.X &&
                        visible.Y < work.Bottom && visible.Bottom > work.Y;
        var probe = overlaps ? ClampToWork(visible, work) : visible;
        int leftDistance = Math.Abs(probe.X - work.X);
        int rightDistance = Math.Abs(work.Right - probe.Right);
        int topDistance = Math.Abs(probe.Y - work.Y);
        int bottomDistance = Math.Abs(work.Bottom - probe.Bottom);
        if (pointer is { } p)
        {
            leftDistance = Math.Min(leftDistance, Math.Abs(p.X - work.X));
            rightDistance = Math.Min(rightDistance, Math.Abs(work.Right - p.X));
            topDistance = Math.Min(topDistance, Math.Abs(p.Y - work.Y));
            bottomDistance = Math.Min(bottomDistance, Math.Abs(work.Bottom - p.Y));
        }

        if (leftDistance <= threshold || rightDistance <= threshold)
        {
            if (leftDistance <= rightDistance)
            {
                dx = work.X + gap - visible.X;
                anchor |= IslandSnapAnchor.Left;
            }
            else
            {
                dx = work.Right - gap - visible.Right;
                anchor |= IslandSnapAnchor.Right;
            }
        }

        if (topDistance <= threshold || bottomDistance <= threshold)
        {
            if (topDistance <= bottomDistance)
            {
                dy = work.Y + gap - visible.Y;
                anchor |= IslandSnapAnchor.Top;
            }
            else
            {
                dy = work.Bottom - gap - visible.Bottom;
                anchor |= IslandSnapAnchor.Bottom;
            }
        }

        int x = clampToWork
            ? ClampStart(visible.X + dx, work.X, work.Width, visible.Width)
            : visible.X + dx;
        int y = clampToWork
            ? ClampStart(visible.Y + dy, work.Y, work.Height, visible.Height)
            : visible.Y + dy;
        return new IslandSnapResult(new IslandRect(x, y, visible.Width, visible.Height),
            anchor, x - visible.X, y - visible.Y);
    }

    public static IslandPlacement Capture(IslandRect work, IslandRect baseRect,
        IslandSnapAnchor anchor, double dpi)
    {
        double scale = Dpi(dpi);
        double x = (anchor & IslandSnapAnchor.Left) != 0
            ? (baseRect.X - work.X) / scale
            : (anchor & IslandSnapAnchor.Right) != 0
                ? (work.Right - baseRect.Right) / scale
                : (baseRect.X + baseRect.Width / 2d - (work.X + work.Width / 2d)) / scale;
        double y = (anchor & IslandSnapAnchor.Top) != 0
            ? (baseRect.Y - work.Y) / scale
            : (anchor & IslandSnapAnchor.Bottom) != 0
                ? (work.Bottom - baseRect.Bottom) / scale
                : (baseRect.Y + baseRect.Height / 2d - (work.Y + work.Height / 2d)) / scale;
        return new IslandPlacement(baseRect, anchor, Math.Round(x, 3), Math.Round(y, 3));
    }

    public static IslandRect BaseForVisible(IslandRect visible, int baseWidth, int baseHeight,
        IslandSnapAnchor anchor, IslandOptions options)
    {
        var normalized = options.Normalize();
        var (horizontal, vertical) = Axes(anchor, normalized.ExpandDirection);
        int x = horizontal switch
        {
            Axis.Start => visible.X,
            Axis.End => visible.Right - baseWidth,
            _ => visible.X + (visible.Width - baseWidth) / 2
        };
        int y = vertical switch
        {
            Axis.Start => visible.Y,
            Axis.End => visible.Bottom - baseHeight,
            _ => visible.Y + (visible.Height - baseHeight) / 2
        };
        return new IslandRect(x, y, baseWidth, baseHeight);
    }

    public static IslandRect ClampToWork(IslandRect rect, IslandRect work) =>
        new(ClampStart(rect.X, work.X, work.Width, rect.Width),
            ClampStart(rect.Y, work.Y, work.Height, rect.Height), rect.Width, rect.Height);

    public static bool CanDrag(IslandOptions options)
    {
        var normalized = options.Normalize();
        return normalized.PositionMode == IslandPositionMode.Free && !normalized.LockPosition;
    }

    public static bool IsDocked(IslandOptions options) =>
        options.PositionMode == IslandPositionMode.Free && options.SnapEdges &&
        options.Anchor != IslandSnapAnchor.None &&
        (options.EdgeDocked ?? (options.Anchor != IslandSnapAnchor.Top || options.PositionX != 0));

    public static IslandRect DockRect(IslandRect work, IslandRect visible, IslandSnapAnchor anchor,
        double dpi, bool hidden, IslandHideStyle? style = null)
    {
        if (anchor == IslandSnapAnchor.None) return visible;
        bool top = (anchor & IslandSnapAnchor.Top) != 0;
        bool bottom = (anchor & IslandSnapAnchor.Bottom) != 0;
        bool left = (anchor & IslandSnapAnchor.Left) != 0;
        bool right = (anchor & IslandSnapAnchor.Right) != 0;
        int dip = style switch { IslandHideStyle.Brand => 20, IslandHideStyle.Strip => 4,
            IslandHideStyle.Invisible => 2, _ => 6 };
        int thickness = Math.Max(1, Round(dip * Dpi(dpi)));
        int length = Math.Max(1, Round((style == IslandHideStyle.Brand ? 56 : 64) * Dpi(dpi)));
        int w = hidden ? Math.Min(visible.Width, top || bottom ? length : thickness) : visible.Width;
        int h = hidden ? Math.Min(visible.Height, top || bottom ? thickness : length) : visible.Height;
        int x = left ? work.X : right ? work.Right - w : visible.X + (visible.Width - w) / 2;
        int y = top ? work.Y : bottom ? work.Bottom - h : visible.Y + (visible.Height - h) / 2;
        return ClampToWork(new IslandRect(x, y, w, h), work);
    }

    public static int PointerDelay(bool entered, bool capsule, bool pinned, bool keyboard,
        IslandOptions options, bool docked = false, bool hidden = false)
    {
        if (pinned || keyboard) return 0;
        if (hidden) return entered ? options.WakeMs : 0;
        if (entered) return options.Hover && capsule ? options.HoverMs : 0;
        if (!capsule) return options.CollapseMs;
        return docked && options.AutoHide ? options.HideMs : 0;
    }

    private enum Axis
    {
        Start,
        Center,
        End
    }

    private static (Axis Horizontal, Axis Vertical) Axes(
        IslandRect work, IslandRect baseRect, IslandOptions options)
    {
        bool hasHorizontal = (options.Anchor & (IslandSnapAnchor.Left | IslandSnapAnchor.Right)) != 0;
        bool hasVertical = (options.Anchor & (IslandSnapAnchor.Top | IslandSnapAnchor.Bottom)) != 0;
        var (horizontal, vertical) = Axes(options.Anchor, options.ExpandDirection);

        if (options.ExpandDirection == IslandExpandDirection.Auto && !hasHorizontal && !hasVertical)
        {
            horizontal = work.Right - baseRect.X >= baseRect.Right - work.X ? Axis.Start : Axis.End;
            vertical = work.Bottom - baseRect.Y >= baseRect.Bottom - work.Y ? Axis.Start : Axis.End;
        }
        return (horizontal, vertical);
    }

    private static (Axis Horizontal, Axis Vertical) Axes(
        IslandSnapAnchor anchor, IslandExpandDirection direction)
    {
        bool hasHorizontal = (anchor & (IslandSnapAnchor.Left | IslandSnapAnchor.Right)) != 0;
        bool hasVertical = (anchor & (IslandSnapAnchor.Top | IslandSnapAnchor.Bottom)) != 0;
        Axis horizontal = (anchor & IslandSnapAnchor.Left) != 0 ? Axis.Start
            : (anchor & IslandSnapAnchor.Right) != 0 ? Axis.End : Axis.Center;
        Axis vertical = (anchor & IslandSnapAnchor.Top) != 0 ? Axis.Start
            : (anchor & IslandSnapAnchor.Bottom) != 0 ? Axis.End : Axis.Center;
        if (direction == IslandExpandDirection.Auto) return (horizontal, vertical);
        return direction switch
        {
            IslandExpandDirection.Down => (hasHorizontal ? horizontal : Axis.Center, Axis.Start),
            IslandExpandDirection.Up => (hasHorizontal ? horizontal : Axis.Center, Axis.End),
            IslandExpandDirection.Right => (Axis.Start, hasVertical ? vertical : Axis.Center),
            _ => (Axis.End, hasVertical ? vertical : Axis.Center)
        };
    }

    private static IslandRect Fixed(IslandRect work, int width, int height,
        double dpi, IslandFixedPosition position, double edgeGap)
    {
        int gap = Round(edgeGap * dpi);
        int x = position switch
        {
            IslandFixedPosition.TopLeft or IslandFixedPosition.Left or IslandFixedPosition.BottomLeft =>
                work.X + gap,
            IslandFixedPosition.TopRight or IslandFixedPosition.Right or IslandFixedPosition.BottomRight =>
                work.Right - width - gap,
            _ => work.X + (work.Width - width) / 2
        };
        int y = position switch
        {
            IslandFixedPosition.TopLeft or IslandFixedPosition.Top or IslandFixedPosition.TopRight =>
                work.Y + gap,
            IslandFixedPosition.BottomLeft or IslandFixedPosition.Bottom or IslandFixedPosition.BottomRight =>
                work.Bottom - height - gap,
            _ => work.Y + (work.Height - height) / 2
        };
        return new IslandRect(ClampStart(x, work.X, work.Width, width),
            ClampStart(y, work.Y, work.Height, height), width, height);
    }

    private static double Dpi(double dpi) => double.IsFinite(dpi) && dpi > 0 ? dpi : 1;

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static int ClampStart(int value, int workStart, int workLength, int size)
    {
        int max = workStart + Math.Max(0, workLength - size);
        return Math.Clamp(value, workStart, max);
    }
}
