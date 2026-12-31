using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Settings;
using Gdi = System.Drawing;
using Gdi2 = System.Drawing.Drawing2D;
using GdiImaging = System.Drawing.Imaging;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 任务栏贴片的绘制：把"每台设备一格"画进一张 32 位预乘 ARGB 位图，交给原生分层窗口提交 （贴片是 <c>SetParent</c> 进任务栏的**原生子窗口**，用不了 XAML，原理见 runtime-pitfalls.md §16）。
/// 2026/10/12 17:20:14 xliu
/// **不画底色与边框**——贴片是浮在任务栏上的读数，加了底框就会糊出一个突兀的方块。
/// </summary>
public static class TaskbarPillRenderer
{
    /// <summary>贴片左右内边距（DIP）。</summary>
    public const double PadH = 3;

    private const double BoltW = 7, BoltH = 11;

    private static readonly Gdi.Bitmap MeasureBmp = new(1, 1, GdiImaging.PixelFormat.Format32bppPArgb);
    private static readonly Gdi.Graphics MeasureG = Gdi.Graphics.FromImage(MeasureBmp);

    private static readonly Dictionary<(string Text, string Font, float Size, Gdi.FontStyle Style), float> SampleWidths = new();

    private static float SampleWidth(string text, Gdi.Font font, Gdi.StringFormat sf)
    {
        var key = (text, font.Name, font.Size, font.Style);
        if (!SampleWidths.TryGetValue(key, out float width))
            SampleWidths[key] = width = Measure(MeasureG, text, font, sf);
        return width;
    }

    /// <summary>贴片前景配色。**没有底色/边框**，只有前景三项。</summary>
    public readonly record struct Skin(Gdi.Color Divider, Gdi.Color IconStroke, Gdi.Color Text);

    public static Skin SkinFor(bool light) => light
        ? new Skin(
            Divider: Gdi.Color.FromArgb(0x33, 0x00, 0x00, 0x00),
            IconStroke: Gdi.Color.FromArgb(0xFF, 0x5F, 0x5E, 0x5A),
            Text: Gdi.Color.FromArgb(0xFF, 0x1F, 0x1F, 0x1F))
        : new Skin(
            Divider: Gdi.Color.FromArgb(0x3D, 0xFF, 0xFF, 0xFF),
            IconStroke: Gdi.Color.FromArgb(0xFF, 0xD2, 0xD2, 0xD2),
            Text: Gdi.Color.FromArgb(0xFF, 0xFF, 0xFF));

    /// <summary>悬停命中一格：客户区边界与提示文案同源自绘制，避免另算宽度偏一两个像素。</summary>
    public readonly record struct HitChip(string Id, string Tip, int X, int Width, int Y, int Height);

    /// <summary>折叠格（+N）的稳定 Id，重绘后仍能对上同一悬停目标。</summary>
    public const string OverflowHitId = ":overflow:";

    /// <summary>画一整条贴片，返回位图；<paramref name="widthPx"/> 是按样本文本预留的稳定宽度。</summary>
    internal static Gdi.Bitmap Render(
        IReadOnlyList<DeviceStatus> devices, IReadOnlyList<string> overflowNames,
        IReadOnlyDictionary<string, ResolvedDeviceIcon> iconKeys,
        IReadOnlyDictionary<string, RemainingTimeEstimateResult>? remainingTimeEstimates,
        Skin skin, int heightPx, float scale, out int widthPx, out IReadOnlyList<HitChip> hits,
        TaskbarLayout.Metric[] metrics, int budget, int layout, PillOptions options, int verticalWidth = 0)
    {
        bool vertical = verticalWidth > 0;
        int Px(double dip) => (int)Math.Round(dip * scale);
        int pad = vertical ? 1 : Px(PadH);
        int gap = Px(!options.Advanced && layout == 2 ? Math.Min(3, options.Gap) : options.Gap);
        using var font = new Gdi.Font(PillOptions.Fonts[options.Font], Px(options.Size),
            options.Bold ? Gdi.FontStyle.Bold : Gdi.FontStyle.Regular, Gdi.GraphicsUnit.Pixel);
        using var sf = (Gdi.StringFormat)Gdi.StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= Gdi.StringFormatFlags.NoWrap | Gdi.StringFormatFlags.MeasureTrailingSpaces;
        sf.LineAlignment = Gdi.StringAlignment.Center;
        MeasureG.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        int Sample(string text) => (int)Math.Ceiling(SampleWidth(text, font, sf)) + 2;
        int Actual(string text) => (int)Math.Ceiling(Measure(MeasureG, text, font, sf)) + 2;
        int line = (int)Math.Ceiling(font.GetHeight(MeasureG));
        int icon = Px(options.IconSize);
        int bolt = Px(9);
        int digits = Sample("100%");
        int chipWidth = digits + bolt + (icon > 0 ? icon + Px(2) : 0);
        bool stackIcon = vertical && chipWidth > verticalWidth - pad * 2;
        if (stackIcon) chipWidth = Math.Max(digits, icon + bolt);
        int rowHeight = stackIcon ? line + Math.Max(icon, Px(12)) : Math.Max(line, icon);
        bool pair = !vertical && heightPx >= rowHeight * 2;
        int available = (vertical ? verticalWidth : budget) - pad * 2;
        int align = options.Alignment;
        var cells = new Dictionary<int, Cell>();
        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            cells.Add(10 + i, new Cell(d.Id, PercentText(d), $"{d.DisplayName} {PercentText(d)}", chipWidth, d));
        }
        var keys = cells.Keys.ToList();
        foreach (var metric in metrics)
        {
            int key = System.Numerics.BitOperations.TrailingZeroCount((uint)metric.Flag);
            string title = metric.Heading == null ? "" : options.ShortLabels ? "今日 " : "今日流量 ";
            string Compact(string text) => text.Replace("CPU ", "C ").Replace("GPU ", "G ")
                .Replace("RAM ", "M ").Replace("B/s", "").Replace("b/s", "b");
            string Value(string text, bool brief) => brief ? Compact(text) : text;
            Cell Make(bool brief)
            {
                string label = brief && title.Length > 0 ? "今 " : title;
                string text = label + Value(metric.Text, brief);
                int width = Math.Max(Sample(label + Value(metric.WidthSample, brief)), Actual(text));
                return new Cell(":sys:" + metric.Flag, text, metric.Tooltip, width);
            }
            var cell = Make(options.ShortLabels);
            cells.Add(key, cell);
            keys.Add(key);
        }
        if (options.Advanced) keys = options.Order(keys).ToList();
        if (keys.Count == 0 && overflowNames.Count == 0)
        {
            keys.Add(-1);
            cells.Add(-1, new Cell(":empty:", "暂无在线设备", "暂无在线设备", Sample("暂无在线设备")));
        }

        // 先保留低电设备和折叠入口，再按用户顺序尝试装入其余项目。
        var priority = keys.OrderBy(k => k >= 10 ? k : int.MaxValue).ToArray();
        var placed = new List<(Cell Cell, Gdi.Rectangle Rect)>();
        int width = 0, height = 0;
        bool Fit(HashSet<int> keep)
        {
            placed.Clear();
            var hidden = keys.Where(k => !keep.Contains(k)).Select(k => cells[k].Tip).Concat(overflowNames).ToArray();
            var columns = new List<List<Cell>>();
            int last = -1;
            foreach (int key in keys.Where(keep.Contains))
            {
                bool lower = options.Advanced ? options.Lower.Contains(key) :
                    layout == 1 || (layout == 3 && key is >= 0 and < 10 && last is >= 0 and < 10 &&
                        new TaskbarLayout.Metric(1 << key, "").Group == new TaskbarLayout.Metric(1 << last, "").Group);
                if (pair && lower && columns.Count > 0 && columns[^1].Count == 1) columns[^1].Add(cells[key]);
                else columns.Add([cells[key]]);
                last = key;
            }
            if (hidden.Length > 0)
            {
                string count = $"+{hidden.Length}";
                columns.Add([new Cell(OverflowHitId, count, string.Join("\n", hidden), Actual(count))]);
            }
            int cursor = 0;
            foreach (var column in columns)
            {
                int w = column.Max(c => c.Width);
                if (w > available || (!vertical && (cursor + w > available || heightPx < line))) return false;
                if (vertical && cursor + rowHeight > budget) return false;
                for (int row = 0; row < column.Count; row++)
                {
                    int y = vertical ? cursor : row * heightPx / column.Count;
                    int h = vertical ? rowHeight : (row + 1) * heightPx / column.Count - y;
                    var rect = new Gdi.Rectangle(vertical ? pad : pad + cursor, y, vertical ? available : w, h);
                    placed.Add((column[row], rect));
                }
                cursor += (vertical ? rowHeight : w) + gap;
            }
            width = vertical ? verticalWidth : cursor - gap + 2 * pad;
            height = vertical ? cursor - gap : heightPx;
            return placed.Count > 0;
        }

        var visible = keys.ToHashSet();
        if (!Fit(visible))
        {
            // 紧张时先缩短标签与单位，仍按实际字形度量，不对像素做拉伸。
            foreach (var m in metrics)
            {
                int key = System.Numerics.BitOperations.TrailingZeroCount((uint)m.Flag);
                string Short(string value) => (m.Flag == 32 ? "今 " : "") + value.Replace("CPU ", "C ")
                    .Replace("GPU ", "G ").Replace("RAM ", "M ").Replace("B/s", "").Replace("b/s", "b");
                var value = Short(m.Text);
                cells[key] = cells[key] with { Text = value, Width = Math.Max(Actual(value), Sample(Short(m.WidthSample))) };
            }
            if (!Fit(visible))
            {
                visible.Clear();
                foreach (int key in priority)
                {
                    visible.Add(key);
                    if (!Fit(visible)) visible.Remove(key);
                }
                if (!Fit(visible) || keys[0] == -1)
                {
                    widthPx = 0;
                    hits = [];
                    return new Gdi.Bitmap(1, 1, GdiImaging.PixelFormat.Format32bppPArgb);
                }
            }
        }
        widthPx = width;
        var bitmap = new Gdi.Bitmap(width, height, GdiImaging.PixelFormat.Format32bppPArgb);
        using var g = Gdi.Graphics.FromImage(bitmap);
        g.SmoothingMode = Gdi2.SmoothingMode.AntiAlias;
        g.TextRenderingHint = MeasureG.TextRenderingHint;
        g.Clear(Gdi.Color.FromArgb(1, 0, 0, 0));
        var result = new List<HitChip>();
        bool contrast = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        foreach (var (cell, rect) in placed)
        {
            int x = rect.X + (rect.Width - cell.Width) * (vertical ? 1 : align) / 2;
            string tip = cell.Tip;
            if (cell.Device is { } d)
            {
                if (remainingTimeEstimates != null && remainingTimeEstimates.TryGetValue(d.Id, out var estimate))
                    tip += estimate.IsAvailable ? $"\n约{RemainingTimeEstimator.FormatWithTotalHours(estimate.Remaining!.Value)}剩余" : $"\n{estimate.Explain()}";
                if (PointerTelemetryFormatter.Summary(d, DateTimeOffset.Now) is { } pointer) tip += $"\n{pointer}";
            }
            if (cell.Id != ":empty:") result.Add(new HitChip(cell.Id, tip, rect.X, rect.Width, rect.Y, rect.Height));
            var saved = g.Save();
            g.SetClip(rect);
            g.TranslateTransform(x, rect.Y);
            int textX = 0, textY = 0;
            var color = skin.Text;
            if (cell.Device is { } device)
            {
                bool charging = DeviceStatusFormatter.IsCharging(device.Charging);
                var state = contrast ? skin.Text : UiPalette.ToDrawing(UiPalette.BatteryLevel(device.BatteryPercent, charging));
                int top = stackIcon ? rect.Height - line : rect.Height;
                int size = Math.Min(icon, top);
                int start = stackIcon ? (cell.Width - size - bolt) / 2 : 0;
                if (size > 0 && iconKeys.TryGetValue(device.Id, out var asset))
                {
                    var box = new Gdi.RectangleF(start, (top - size) / 2, size, size);
                    if (asset.IsCustom) App.Services.DeviceIcons.DrawGlyph(g, asset, state, box);
                    else DeviceIconFactory.DrawGlyph(g, asset.BuiltInKey, state, box);
                }
                if (charging) DrawBolt(g, state, start + size, top, scale);
                if (stackIcon) textY = top;
                else textX = cell.Width - digits;
                if (!charging && device.BatteryPercent <= 20 && !contrast) color = state;
            }
            int space = cell.Width - textX;
            textX += Math.Max(0, space - Actual(cell.Text)) * (vertical ? 1 : align) / 2;
            DrawText(g, cell.Text, font, color, new Gdi.RectangleF(textX, textY, space, rect.Height - textY), sf);
            g.Restore(saved);
        }
        hits = result;
        return bitmap;
    }

    private sealed record Cell(string Id, string Text, string Tip, int Width, DeviceStatus? Device = null);

    /// <summary>充电闪电：**自绘多边形而不是画 "⚡" 字符**——字体缺字形时会渲染成方块（runtime-pitfalls.md §5.3）。</summary>
    private static void DrawBolt(Gdi.Graphics g, Gdi.Color color, float x, int heightPx, float scale)
    {
        float w = (float)(BoltW * scale), h = (float)(BoltH * scale);
        float top = (heightPx - h) / 2f;
        using var path = new Gdi2.GraphicsPath();
        path.AddPolygon(
        [
            new Gdi.PointF(x + w * 0.58f, top),
            new Gdi.PointF(x, top + h * 0.56f),
            new Gdi.PointF(x + w * 0.42f, top + h * 0.56f),
            new Gdi.PointF(x + w * 0.30f, top + h),
            new Gdi.PointF(x + w, top + h * 0.42f),
            new Gdi.PointF(x + w * 0.54f, top + h * 0.42f),
        ]);
        using var brush = new Gdi.SolidBrush(color);
        g.FillPath(brush, path);
    }

    private static void DrawText(Gdi.Graphics g, string text, Gdi.Font font, Gdi.Color color, Gdi.RectangleF rect, Gdi.StringFormat sf)
    {
        using var brush = new Gdi.SolidBrush(color);
        g.DrawString(text, font, brush, rect, sf);
    }

    private static float Measure(Gdi.Graphics g, string text, Gdi.Font font, Gdi.StringFormat sf) =>
        g.MeasureString(text, font, Gdi.PointF.Empty, sf).Width;

    private static string PercentText(DeviceStatus d) => d.BatteryPercent.HasValue ? $"{d.BatteryPercent}%" : "—";

}
