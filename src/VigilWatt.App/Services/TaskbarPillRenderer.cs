using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Settings;
using Gdi = System.Drawing;
using Gdi2 = System.Drawing.Drawing2D;
using GdiImaging = System.Drawing.Imaging;

using VigilWatt.App.Localization;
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

    private const double IconBox = 14;
    private const double IconTextGap = 2;
    private const double BoltW = 7, BoltH = 11;
    private const double DividerW = 1, DividerH = 14;
    private const double PercentFontSize = 13;
    private const double EmptyFontSize = 12;
    private const double EmptyTextWidthDip = 104;

    /// <summary>宽度余量（像素）：字宽量出来差一两个像素就会把最右一格挤出窗口（历史事故）。</summary>
    private const int SlackPx = 2;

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
        Skin skin, int heightPx, float scale, out int widthPx, out IReadOnlyList<HitChip> hits, TaskbarLayout.Metric[][] metrics, int budget, int layout = 0)
    {
        int total = devices.Count + (overflowNames.Count > 0 ? 1 : 0);
        int lines = layout == 1 && heightPx >= 32 * scale && total > 1 ? 2 : 1;
        float chipScale = layout == 2 || lines == 2 ? scale * 0.9f : scale;
        using var percentFont = new Gdi.Font("Microsoft YaHei UI", (float)(PercentFontSize * chipScale), Gdi.FontStyle.Bold, Gdi.GraphicsUnit.Pixel);
        using var plainFont = new Gdi.Font("Microsoft YaHei UI", (float)(EmptyFontSize * scale), Gdi.FontStyle.Regular, Gdi.GraphicsUnit.Pixel);
        using var sf = (Gdi.StringFormat)Gdi.StringFormat.GenericTypographic.Clone();
        sf.FormatFlags |= Gdi.StringFormatFlags.NoWrap | Gdi.StringFormatFlags.MeasureTrailingSpaces;
        sf.LineAlignment = Gdi.StringAlignment.Center;

        int room = budget - SlackPx - (int)Math.Ceiling(PadH * 2 * scale);
        var items = metrics.Select(column => column.Select(metric =>
            new Piece(PieceKind.Metric, null, metric.Flag, metric.Tooltip, 0,
                Math.Max(SampleWidth(metric.WidthSample, plainFont, sf),
                    metric.Heading is { } title ? SampleWidth(title, plainFont, sf) : 0),
                Metric: metric)).ToArray()).ToArray();
        var pieces = new List<Piece>();
        float contentW;
        int visible;
        for (int keep = devices.Count; ; keep--)
        {
            var hidden = devices.Skip(keep).Select(d => d.DisplayName).Concat(overflowNames).ToArray();
            var entries = devices.Take(keep).Select(d => new Piece(PieceKind.Chip, d, 0, null, 0,
                ChipWidth(d, chipScale, percentFont, sf))).ToList();
            if (hidden.Length > 0)
                entries.Add(new Piece(PieceKind.Overflow, null, hidden.Length, string.Join("\n", hidden), 0,
                    Measure(MeasureG, $"+{hidden.Length}", percentFont, sf)));
            if (entries.Count == 0 && items.Length == 0)
                entries.Add(new Piece(PieceKind.Empty, null, 0, null, 0, (float)(EmptyTextWidthDip * scale)));

            int deviceColumns = (entries.Count + lines - 1) / lines;
            var columns = entries.Chunk(lines).Concat(items).ToArray();
            float gap = (float)((layout == 2 ? 3 : IconTextGap * 2 + DividerW) * scale);
            var widths = columns.Select((column, i) =>
                TaskbarLayout.ColumnWidth(column.Max(p => p.Width), gap, i == 0)).ToArray();
            int count = AppSettings.VisibleMetricCount(room, widths);
            if (keep > 1 && count < deviceColumns + Math.Min(1, items.Length)) continue;
            count = Math.Max(count, Math.Max(1, deviceColumns));
            contentW = 0;
            for (int i = 0; i < count; i++)
            {
                float x = contentW;
                if (i > 0)
                {
                    if (i < deviceColumns && layout != 2)
                        pieces.Add(new Piece(PieceKind.Divider, null, 0, null, x + (float)(IconTextGap * scale), 0));
                    x += gap;
                }
                for (int row = 0; row < columns[i].Length; row++)
                    pieces.Add(columns[i][row] with
                    {
                        X = x, Row = row, Rows = columns[i].Length,
                        Width = widths[i] - (i == 0 ? 0 : gap)
                    });
                contentW += widths[i];
            }
            visible = count - deviceColumns;
            break;
        }
        int width = (int)Math.Ceiling(contentW + PadH * 2 * scale) + SlackPx;
        var bmp = new Gdi.Bitmap(width, heightPx, GdiImaging.PixelFormat.Format32bppPArgb);

        using (var g = Gdi.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Gdi2.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.Clear(Gdi.Color.Transparent);
            using (var hit = new Gdi.SolidBrush(Gdi.Color.FromArgb(1, 0, 0, 0)))
                g.FillRectangle(hit, 0, 0, width, heightPx);
            DrawPieces(g, pieces, iconKeys, skin, heightPx, scale, percentFont, plainFont, sf, chipScale);
        }

        widthPx = width;
        var allHits = BuildHits(pieces, scale, remainingTimeEstimates, heightPx);
        if (visible < metrics.Length && allHits.Count > 0)
            allHits[^1] = allHits[^1] with { Tip = allHits[^1].Tip + "\n" + string.Join("\n", metrics.Skip(visible).SelectMany(c => c).Select(m => m.Tooltip)) };
        hits = allHits;
        return bmp;
    }

    private enum PieceKind { Chip, Divider, Overflow, Empty, Metric }

    private readonly record struct Piece(PieceKind Kind, DeviceStatus? Device, int IndexOrCount, string? Text,
        float X, float Width, int Row = 0, int Rows = 1, TaskbarLayout.Metric? Metric = null);

    private static List<HitChip> BuildHits(List<Piece> pieces, float scale, IReadOnlyDictionary<string, RemainingTimeEstimateResult>? remainingTimeEstimates, int heightPx)
    {
        float padLeft = (float)(PadH * scale);
        var hits = new List<HitChip>();
        foreach (var piece in pieces)
        {
            int y = piece.Row * heightPx / piece.Rows;
            int h = (piece.Row + 1) * heightPx / piece.Rows - y;
            if (piece.Kind == PieceKind.Metric)
                hits.Add(new HitChip(":sys:" + piece.IndexOrCount, piece.Text!,
                    (int)Math.Floor(padLeft + piece.X), (int)Math.Ceiling(piece.Width), y, h));
            else if (piece.Kind == PieceKind.Chip && piece.Device != null)
            {
                string tip = piece.Device.DisplayName;
                if (remainingTimeEstimates != null && remainingTimeEstimates.TryGetValue(piece.Device.Id, out var remaining))
                    tip += remaining.IsAvailable
                        ? Strings.Current.Format("S_bf0d125de7", RemainingTimeEstimator.FormatWithTotalHours(remaining.Remaining!.Value))
                        : $"\n{remaining.Explain()}";
                // 贴片横向放不下 DPI（单格会从 60px 涨到 120px），只挂在悬停提示里，宽度零成本
                if (PointerTelemetryFormatter.Summary(piece.Device, DateTimeOffset.Now) is { } pointer)
                    tip += $"\n{pointer}";
                hits.Add(new HitChip(
                    piece.Device.Id, tip,
                    (int)Math.Floor(padLeft + piece.X), (int)Math.Ceiling(piece.Width), y, h));
            }
            else if (piece.Kind == PieceKind.Overflow && !string.IsNullOrEmpty(piece.Text))
            {
                hits.Add(new HitChip(
                    OverflowHitId, piece.Text,
                    (int)Math.Floor(padLeft + piece.X), (int)Math.Ceiling(piece.Width), y, h));
            }
        }
        return hits;
    }

    private static float ChipWidth(DeviceStatus d, float scale, Gdi.Font percentFont, Gdi.StringFormat sf)
    {
        float w = (float)(IconBox * scale) + (float)(IconTextGap * scale);
        if (DeviceStatusFormatter.IsCharging(d.Charging))
            w += (float)(BoltW * scale) + (float)(IconTextGap * scale);
        return w + SampleWidth("100%", percentFont, sf);
    }

    private static void DrawPieces(
        Gdi.Graphics g, List<Piece> pieces, IReadOnlyDictionary<string, ResolvedDeviceIcon> iconKeys,
        Skin skin, int heightPx, float scale,
        Gdi.Font percentFont, Gdi.Font plainFont, Gdi.StringFormat sf, float chipScale)
    {
        float padLeft = (float)(PadH * scale);

        foreach (var piece in pieces)
        {
            float x = padLeft + piece.X;
            int y = piece.Row * heightPx / piece.Rows;
            int h = (piece.Row + 1) * heightPx / piece.Rows - y;
            g.TranslateTransform(0, y);
            switch (piece.Kind)
            {
                case PieceKind.Divider:
                    using (var b = new Gdi.SolidBrush(skin.Divider))
                        g.FillRectangle(b, x, (heightPx - (float)(DividerH * scale)) / 2f, (float)(DividerW * scale), (float)(DividerH * scale));
                    break;

                case PieceKind.Metric:
                    if (piece.Metric is { Heading: { } heading } metric)
                    {
                        var state = g.Save();
                        try
                        {
                            float rowHeight = Math.Max(h / 2f, 16 * scale);
                            g.ScaleTransform(1, h / (2 * rowHeight));
                            DrawMetric(g, heading, plainFont, skin.Text, x, piece.Width, rowHeight, sf, true);
                            g.TranslateTransform(0, rowHeight);
                            DrawMetric(g, metric.Text, plainFont, skin.Text, x, piece.Width, rowHeight, sf, true);
                        }
                        finally { g.Restore(state); }
                    }
                    else DrawMetric(g, piece.Text!, plainFont, skin.Text, x, piece.Width, h, sf);
                    break;

                case PieceKind.Empty:
                    DrawText(g, Strings.Current.Get("S_fbaff846cc"), plainFont, Fade(skin.Text, 0.6f), new Gdi.RectangleF(x, 0, piece.Width, heightPx), sf);
                    break;

                case PieceKind.Overflow:
                    DrawText(g, $"+{piece.IndexOrCount}", percentFont, Fade(skin.Text, 0.6f), new Gdi.RectangleF(x, 0, piece.Width + 2, h), sf);
                    break;

                case PieceKind.Chip:
                    DrawChip(
                        g, piece.Device!,
                        iconKeys.TryGetValue(piece.Device!.Id, out var iconKey)
                            ? iconKey
                            : new ResolvedDeviceIcon(
                                BuiltInDeviceIconCatalog.GenericKey, null, DeviceIconColorMode.Original),
                        skin, x, h, chipScale, percentFont, sf);
                    break;
            }
            g.TranslateTransform(0, -y);
        }
    }

    private static void DrawMetric(Gdi.Graphics g, string text, Gdi.Font font, Gdi.Color color,
        float x, float width, float height, Gdi.StringFormat sf, bool center = false)
    {
        // 超出样本的读数只在本格内压缩，避免相邻列和悬停区域跟着移动。
        float actual = Measure(g, text, font, sf);
        if (center) x += Math.Max(0, width - actual) / 2;
        var state = g.Save();
        try
        {
            g.TranslateTransform(x, 0);
            if (actual > width) g.ScaleTransform(width / actual, 1);
            DrawText(g, text, font, color, new Gdi.RectangleF(0, 0, Math.Max(width, actual) + 1, height), sf);
        }
        finally { g.Restore(state); }
    }

    private static void DrawChip(
        Gdi.Graphics g, DeviceStatus d, ResolvedDeviceIcon icon, Skin skin, float x, int heightPx, float scale,
        Gdi.Font percentFont, Gdi.StringFormat sf)
    {
        var charging = DeviceStatusFormatter.IsCharging(d.Charging);
        var state = UiPalette.ToDrawing(UiPalette.BatteryLevel(d.BatteryPercent, charging));

        float iconBox = (float)(IconBox * scale);
        var iconBoxRect = new Gdi.RectangleF(x, (heightPx - iconBox) / 2f, iconBox, iconBox);
        if (icon.IsCustom)
            App.Services.DeviceIcons.DrawGlyph(g, icon, state, iconBoxRect);
        else
            DeviceIconFactory.DrawGlyph(g, icon.BuiltInKey, skin.IconStroke, iconBoxRect);
        x += iconBox + (float)(IconTextGap * scale);

        if (charging)
        {
            DrawBolt(g, state, x, heightPx, scale);
            x += (float)(BoltW * scale) + (float)(IconTextGap * scale);
        }

        var text = PercentText(d);
        DrawText(g, text, percentFont, state, new Gdi.RectangleF(x, 0, Measure(g, text, percentFont, sf) + 2, heightPx), sf);
    }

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

    private static string PercentText(DeviceStatus d) => d.BatteryPercent.HasValue ? $"{d.BatteryPercent}%" : "--";

    private static Gdi.Color Fade(Gdi.Color c, float factor) =>
        Gdi.Color.FromArgb((int)(c.A * factor), c.R, c.G, c.B);
}
