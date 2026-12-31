namespace VigilWatt.App.Services;

/// <summary>屏幕坐标下的像素矩形（左上角 + 宽高）。任务栏定位全程物理像素，包一个类型免得四处传四个 int。</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;

    public int Bottom => Top + Height;
}

/// <summary>
/// 功 能： 任务栏贴片的定位数学：零 WinRT、零 P/Invoke 的纯函数，直接链进测试项目（R8）。
/// 2026/10/10 21:34:00 xliu
/// 窗口类只负责"把值喂进来、把结果写进 AppWindow"——算错位置这种事必须能在单测里复现。
/// </summary>
public static class TaskbarLayout
{
    internal readonly record struct Metric(int Flag, string Text)
    {
        public int Group => Flag switch
        {
            1 or 2 => 1,
            4 or 16 => 4,
            64 or 128 => 64,
            256 or 512 => 256,
            _ => Flag
        };

        public string? Heading => Flag == 32 ? "今日流量" : null;
        public string Tooltip => Heading is { } heading ? $"{heading}\n{Text}" : Text;

        public string WidthSample => Flag switch
        {
            1 => "↓ 888.8 MB/s",
            2 => "↑ 888.8 MB/s",
            4 => "CPU 100%",
            8 => "RAM 100%",
            16 => "GPU 100%",
            32 => "888.8 GB",
            64 => "CPU 100.8 °C",
            128 => "GPU 100.8 °C",
            256 => "CPU 888.8 W",
            512 => "GPU 888.8 W",
            _ => throw new ArgumentOutOfRangeException(nameof(Flag))
        };
    }

    internal static Metric[][] GroupMetrics(IEnumerable<Metric> metrics, bool pair) =>
        pair ? metrics.GroupBy(item => item.Group).SelectMany(group => group.Chunk(2)).ToArray()
             : metrics.Select(item => new[] { item }).ToArray();

    internal static int ColumnWidth(float widest, float gap, bool first) =>
        (int)Math.Ceiling(widest + (first ? 0 : gap));

    // 扣除占用区两侧的安全间隔。只使用连续区间，重叠窗口不会重复扣减。
    public static int FreeLength(PixelRect bar, IEnumerable<PixelRect> occupied, int gap)
    {
        bool horizontal = IsHorizontal(bar);
        int start = (horizontal ? bar.Left : bar.Top) + EdgeInsetPx;
        int end = (horizontal ? bar.Right : bar.Bottom) - EdgeInsetPx;
        int cursor = start, longest = 0;
        foreach (var r in occupied.Where(r => r.Width > 0 && r.Height > 0 &&
            r.Left < bar.Right && r.Right > bar.Left && r.Top < bar.Bottom && r.Bottom > bar.Top)
            .OrderBy(r => horizontal ? r.Left : r.Top))
        {
            int left = (horizontal ? r.Left : r.Top) - gap;
            int right = (horizontal ? r.Right : r.Bottom) + gap;
            longest = Math.Max(longest, Math.Min(end, left) - cursor);
            cursor = Math.Max(cursor, right);
        }
        return Math.Max(longest, end - cursor);
    }

    /// <summary>贴片与任务栏两端的最小间距（物理像素）。</summary>
    public const int EdgeInsetPx = 4;

    /// <summary>任务栏收起后的判定厚度：自动隐藏后只剩约 2px 的一条边，贴片必须跟着一起藏。</summary>
    public const int HiddenThicknessPx = 4;

    /// <summary>任务栏当前是否不可见（自动隐藏已收起）。</summary>
    public static bool IsTaskbarHidden(PixelRect taskbar) =>
        Math.Min(taskbar.Width, taskbar.Height) <= HiddenThicknessPx;

    /// <summary>横向任务栏（贴片左右排）还是竖向（上下排）。</summary>
    public static bool IsHorizontal(PixelRect taskbar) => taskbar.Width >= taskbar.Height;

    /// <summary>贴片高度（物理像素）：按任务栏厚度减上下留白，再夹在 [minDip, maxDip] 内。</summary>
    public static int PillHeight(PixelRect taskbar, double scale, double marginDip, double minDip, double maxDip)
    {
        double thicknessDip = (IsHorizontal(taskbar) ? taskbar.Height : taskbar.Width) / scale;
        return (int)Math.Ceiling(Math.Clamp(thicknessDip - marginDip * 2, minDip, maxDip) * scale);
    }

    /// <summary>
    /// 贴片左上角（物理像素），不避让任务栏上的其它窗口。
    /// </summary>
    public static (int X, int Y) Place(
        PixelRect taskbar, PixelRect tray, int pillW, int pillH, int offset, int gapPx, out int appliedOffset)
        => Place(taskbar, tray, pillW, pillH, offset, gapPx, null, out appliedOffset);

    /// <summary>
    /// 贴片左上角（物理像素）；<paramref name="occupied"/> 是其它软件的矩形，默认位压到时改放最近空位。
    /// </summary>
    public static (int X, int Y) Place(
        PixelRect taskbar, PixelRect tray, int pillW, int pillH, int offset, int gapPx,
        IReadOnlyList<PixelRect>? occupied, out int appliedOffset)
    {
        if (IsHorizontal(taskbar))
        {
            int anchor = (tray.Width > 0 ? tray.Left : taskbar.Right) - pillW - gapPx;
            int min = taskbar.Left + EdgeInsetPx;
            int max = Math.Max(min, taskbar.Right - pillW - EdgeInsetPx);
            int desired = Math.Clamp(anchor + offset, min, max);
            int x = NearestFree(desired, min, max, pillW, gapPx, occupied, tray,
                taskbar.Left, taskbar.Right, horizontal: true);
            appliedOffset = x - anchor;
            return (x, taskbar.Top + (taskbar.Height - pillH) / 2);
        }

        int anchorY = (tray.Height > 0 ? tray.Top : taskbar.Bottom) - pillH - gapPx;
        int minY = taskbar.Top + EdgeInsetPx;
        int maxY = Math.Max(minY, taskbar.Bottom - pillH - EdgeInsetPx);
        int desiredY = Math.Clamp(anchorY + offset, minY, maxY);
        int y = NearestFree(desiredY, minY, maxY, pillH, gapPx, occupied, tray,
            taskbar.Top, taskbar.Bottom, horizontal: false);
        appliedOffset = y - anchorY;

        int centeredX = taskbar.Left + (taskbar.Width - pillW) / 2;
        if (pillW > taskbar.Width)
        {
            // 竖向任务栏只有 40~50px 宽、装不下横向胶囊：居中会让它一半跑到屏幕外，
            // 改挂在"桌面那一侧"——左停靠往右伸、右停靠往左伸
            centeredX = taskbar.Left <= 0 ? taskbar.Left : taskbar.Right - pillW;
        }
        return (centeredX, y);
    }

    /// <summary>在任务栏轴上找离 <paramref name="desired"/> 最近的空位；托盘只在换位时参与判定。</summary>
    private static int NearestFree(
        int desired, int min, int max, int length, int gapPx,
        IReadOnlyList<PixelRect>? occupied, PixelRect tray,
        int axisMin, int axisMax, bool horizontal)
    {
        if (occupied == null || occupied.Count == 0) return desired;
        int count = occupied.Count;

        int trayStart = Math.Max(horizontal ? tray.Left : tray.Top, axisMin);
        int trayEnd = Math.Min(horizontal ? tray.Right : tray.Bottom, axisMax);
        bool hasTray = trayEnd > trayStart;

        bool IsFree(int pos, bool avoidTray)
        {
            if (pos < min || pos > max) return false;
            for (int i = 0; i < count; i++)
            {
                var rect = occupied[i];
                int start = Math.Max(horizontal ? rect.Left : rect.Top, axisMin);
                int end = Math.Min(horizontal ? rect.Right : rect.Bottom, axisMax);
                if (end <= start) continue;
                if (pos < end + gapPx && pos + length > start - gapPx) return false;
            }
            if (avoidTray && hasTray &&
                pos < trayEnd + gapPx && pos + length > trayStart - gapPx) return false;
            return true;
        }

        // 用户自己拖到的位置先尊重：只避开第三方窗口，不因为压到托盘就拽回来
        if (IsFree(desired, avoidTray: false)) return desired;

        int best = desired;
        int bestDistance = int.MaxValue;

        void Consider(int pos)
        {
            pos = Math.Clamp(pos, min, max);
            if (!IsFree(pos, avoidTray: true)) return;
            int distance = Math.Abs(pos - desired);
            if (distance < bestDistance || (distance == bestDistance && pos > best))
            {
                bestDistance = distance;
                best = pos;
            }
        }

        Consider(min);
        Consider(max);
        for (int i = 0; i < count; i++)
        {
            var rect = occupied[i];
            int start = Math.Max(horizontal ? rect.Left : rect.Top, axisMin);
            int end = Math.Min(horizontal ? rect.Right : rect.Bottom, axisMax);
            if (end <= start) continue;
            Consider(start - gapPx - length);
            Consider(end + gapPx);
        }

        // 任务栏被占满时退回默认位：宁可压住，也不能让贴片消失
        return bestDistance == int.MaxValue ? desired : best;
    }

    /// <summary>把记下偏移时的物理像素换算到当前 DPI；Dpi=0 或未变则原样返回（勿逐帧累乘，见 §16.5）。</summary>
    public static int ScaleOffset(int offsetPx, uint storedDpi, uint currentDpi)
    {
        if (storedDpi == 0 || currentDpi == 0 || storedDpi == currentDpi) return offsetPx;
        return (int)Math.Round(offsetPx * (double)currentDpi / storedDpi);
    }

    /// <summary>客户区 X 落在哪一格；分隔缝返回 -1。</summary>
    public static int HitTest(IReadOnlyList<(int X, int Width)> regions, int clientX)
    {
        for (int i = 0; i < regions.Count; i++)
        {
            var r = regions[i];
            if (clientX >= r.X && clientX < r.X + r.Width) return i;
        }
        return -1;
    }

    /// <summary>
    /// 提示框左上角（屏幕坐标）：摆在任务栏朝桌面一侧，水平/竖直对准格子中心，再夹进工作区。
    /// </summary>
    public static (int X, int Y) PlaceTooltip(
        PixelRect taskbar, PixelRect chipScreen, int tipW, int tipH, int gapPx, PixelRect workArea)
    {
        int x, y;
        if (IsHorizontal(taskbar))
        {
            x = chipScreen.Left + (chipScreen.Width - tipW) / 2;
            // Top==0 视为顶栏，否则底栏（主屏底栏 Top 很大；副屏同理）
            y = taskbar.Top <= 0
                ? chipScreen.Bottom + gapPx
                : chipScreen.Top - tipH - gapPx;
        }
        else
        {
            y = chipScreen.Top + (chipScreen.Height - tipH) / 2;
            // Left==0 左停靠 → 提示往右伸到桌面；否则右停靠往左
            x = taskbar.Left <= 0
                ? chipScreen.Right + gapPx
                : chipScreen.Left - tipW - gapPx;
        }

        if (workArea.Width > 0 && workArea.Height > 0)
        {
            x = Math.Clamp(x, workArea.Left, Math.Max(workArea.Left, workArea.Right - tipW));
            y = Math.Clamp(y, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - tipH));
        }
        return (x, y);
    }
}
