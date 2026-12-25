using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace VigilWatt.App.Controls;

/// <summary>
/// 功 能： 电量环：按百分比画一段圆头圆弧，中心留空给页面叠数字。
/// 2026/11/11 22:15:00 20211
/// 不用 ProgressRing——那是不确定态动画，语义不符；圆弧才能同时表达"有值 / 无值"。
/// </summary>
public sealed class BatteryRing : ContentControl
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent), typeof(double), typeof(BatteryRing), new PropertyMetadata(0d, OnVisualChanged));

    /// <summary>false = 没有读数：只画轨道，不画弧（不要用 0% 冒充"没读到"）。</summary>
    public static readonly DependencyProperty IsKnownProperty = DependencyProperty.Register(
        nameof(IsKnown), typeof(bool), typeof(BatteryRing), new PropertyMetadata(true, OnVisualChanged));

    public static readonly DependencyProperty RingColorProperty = DependencyProperty.Register(
        nameof(RingColor), typeof(Color), typeof(BatteryRing),
        new PropertyMetadata(Microsoft.UI.Colors.Gray, OnVisualChanged));

    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(
        nameof(Diameter), typeof(double), typeof(BatteryRing), new PropertyMetadata(76d, OnVisualChanged));

    /// <summary>线宽：详情页 96px 用默认 6.5；列表 60px 用 4.5，按直径等比收细。</summary>
    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(BatteryRing), new PropertyMetadata(6.5d, OnVisualChanged));

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public bool IsKnown
    {
        get => (bool)GetValue(IsKnownProperty);
        set => SetValue(IsKnownProperty, value);
    }

    public Color RingColor
    {
        get => (Color)GetValue(RingColorProperty);
        set => SetValue(RingColorProperty, value);
    }

    public double Diameter
    {
        get => (double)GetValue(DiameterProperty);
        set => SetValue(DiameterProperty, value);
    }

    public double StrokeWidth
    {
        get => (double)GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public BatteryRing()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        Rebuild();
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((BatteryRing)d).Rebuild();

    /// <summary>整块重建：环只有两个形状，重建比逐属性增量改几何更不容易出错。</summary>
    private void Rebuild()
    {
        double size = Diameter;
        double stroke = Math.Clamp(StrokeWidth, 1d, size / 2d);
        Width = size;
        Height = size;

        double radius = (size - stroke) / 2;
        double center = size / 2;
        var grid = new Grid { Width = size, Height = size };

        // 轨道用同色压淡：换成灰色会和"离线"撞色，同色轨道才读得出"这是同一条尺子"
        grid.Children.Add(BuildCircle(center, radius, stroke,
            new SolidColorBrush(Color.FromArgb(0x33, RingColor.R, RingColor.G, RingColor.B))));

        double fraction = IsKnown ? Math.Clamp(Percent / 100d, 0d, 1d) : 0d;
        var brush = new SolidColorBrush(RingColor);

        // 满格：起终点重合的 ArcSegment 画不出来，直接画整圆
        if (fraction >= 0.9999) grid.Children.Add(BuildCircle(center, radius, stroke, brush));
        else if (fraction > 0) grid.Children.Add(BuildArc(center, radius, stroke, fraction, brush));

        Content = grid;
    }

    /// <summary>整圆也走 Path：Ellipse 的描边画在边界内，与圆弧（描边居中）不同心，会差半个线宽。</summary>
    private static XamlPath BuildCircle(double center, double radius, double stroke, Brush brush) => new()
    {
        Data = new EllipseGeometry
        {
            Center = new Point(center, center),
            RadiusX = radius,
            RadiusY = radius,
        },
        Stroke = brush,
        StrokeThickness = stroke,
    };

    /// <summary>从 12 点方向顺时针扫 fraction 圈。</summary>
    private static XamlPath BuildArc(double center, double radius, double stroke, double fraction, Brush brush)
    {
        double sweep = fraction * 360d;
        var figure = new PathFigure
        {
            StartPoint = PointOnCircle(center, radius, -90),
            IsClosed = false,
            IsFilled = false,
        };
        figure.Segments.Add(new ArcSegment
        {
            Point = PointOnCircle(center, radius, -90 + sweep),
            Size = new Size(radius, radius),
            IsLargeArc = sweep > 180,
            SweepDirection = SweepDirection.Clockwise,
        });

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);

        return new XamlPath
        {
            Data = geometry,
            Stroke = brush,
            StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
    }

    private static Point PointOnCircle(double center, double radius, double degrees)
    {
        double radians = degrees * Math.PI / 180d;
        return new Point(center + radius * Math.Cos(radians), center + radius * Math.Sin(radians));
    }
}
