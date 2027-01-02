using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VigilWatt.Core.DeviceIcons;
using Windows.Foundation;
using Windows.UI;

using VigilWatt.App.Localization;
namespace VigilWatt.App.Controls;

/// <summary>
/// 功 能： 上传图标的方形裁剪视口：图片在下平移/缩放，视口内即最终 1:1 图标范围。
/// 2026/12/20 10:30:00 20211
/// </summary>
public sealed class IconCropEditor : ContentControl
{
    public const double DefaultViewportSize = 260;
    private const int MinCropSide = 16;
    private const double MaxZoomLimit = 64;

    private readonly double _viewportSize;
    private readonly Grid _viewport;
    private readonly Image _image;
    private readonly Slider _zoomSlider;
    private readonly TextBlock _zoomText;

    private int _sourceWidth;
    private int _sourceHeight;
    private double _zoom = 1;
    private double _maxZoom = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _syncingZoom;
    private bool _dragging;
    private uint _pointerId;
    private Point _dragStart;
    private double _dragStartOffsetX;
    private double _dragStartOffsetY;

    public event EventHandler? CropChanged;

    public IconCropEditor(double viewportSize = DefaultViewportSize)
    {
        if (viewportSize <= 0) throw new ArgumentOutOfRangeException(nameof(viewportSize));
        _viewportSize = viewportSize;
        Padding = new Thickness(0);
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Left;
        VerticalContentAlignment = VerticalAlignment.Top;

        _image = new Image { Stretch = Stretch.Fill };
        var canvas = new Canvas
        {
            Width = _viewportSize,
            Height = _viewportSize,
            Children = { _image },
        };
        var frame = new Border
        {
            BorderThickness = new Thickness(1.5),
            BorderBrush = GetBrush("AccentFillColorDefaultBrush", Color.FromArgb(255, 0, 113, 227)),
            IsHitTestVisible = false,
        };
        _viewport = new Grid
        {
            Width = _viewportSize,
            Height = _viewportSize,
            Background = GetBrush("SubtleFillColorSecondaryBrush", Color.FromArgb(18, 0, 0, 0)),
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, _viewportSize, _viewportSize) },
            Children = { canvas, frame },
        };
        _viewport.PointerPressed += Viewport_PointerPressed;
        _viewport.PointerMoved += Viewport_PointerMoved;
        _viewport.PointerReleased += Viewport_PointerReleased;
        _viewport.PointerCaptureLost += Viewport_PointerCaptureLost;
        _viewport.PointerWheelChanged += Viewport_PointerWheelChanged;

        _zoomSlider = new Slider
        {
            Minimum = 1,
            Maximum = 1,
            Value = 1,
            StepFrequency = 0.05,
            Width = 150,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_zoomSlider, Strings.Current.Get("S_45215b6544"));
        _zoomSlider.ValueChanged += ZoomSlider_ValueChanged;
        _zoomText = new TextBlock
        {
            Text = "1.0×",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 34,
        };
        var resetButton = new Button
        {
            Content = Strings.Current.Get("S_3d81345303"),
            FontSize = 12,
            Padding = new Thickness(8, 4, 8, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        resetButton.Click += (_, _) => ResetView(raiseEvent: true);
        var zoomRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { _zoomSlider, _zoomText, resetButton },
        };
        Content = new StackPanel { Spacing = 8, Children = { _viewport, zoomRow } };
    }

    public DeviceIconCrop Crop
    {
        get
        {
            if (_sourceWidth <= 0 || _sourceHeight <= 0) return default;
            double minDimension = Math.Min(_sourceWidth, _sourceHeight);
            double scale = _viewportSize / minDimension * _zoom;
            double side = _viewportSize / scale;
            double left = (_sourceWidth - side) / 2 - _offsetX / scale;
            double top = (_sourceHeight - side) / 2 - _offsetY / scale;
            int size = Math.Clamp((int)Math.Round(side), 1, Math.Min(_sourceWidth, _sourceHeight));
            int x = Math.Clamp((int)Math.Round(left), 0, _sourceWidth - size);
            int y = Math.Clamp((int)Math.Round(top), 0, _sourceHeight - size);
            return new DeviceIconCrop(x, y, size);
        }
    }

    public void SetSource(ImageSource source, int width, int height)
    {
        _sourceWidth = width;
        _sourceHeight = height;
        _image.Source = source;
        _maxZoom = Math.Clamp(Math.Min(width, height) / (double)MinCropSide, 1, MaxZoomLimit);
        _zoomSlider.Maximum = _maxZoom;
        ResetView(raiseEvent: false);
    }

    private void ResetView(bool raiseEvent)
    {
        _zoom = 1;
        _offsetX = 0;
        _offsetY = 0;
        SyncZoomSlider();
        ApplyLayout();
        if (raiseEvent) CropChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetZoom(double zoom, bool syncSlider)
    {
        if (_sourceWidth <= 0 || _sourceHeight <= 0) return;
        double next = Math.Clamp(zoom, 1, _maxZoom);
        double ratio = next / _zoom;
        _zoom = next;
        // 以视口中心（裁剪框中心）为锚点缩放，避免缩放时画面跑偏
        _offsetX *= ratio;
        _offsetY *= ratio;
        if (syncSlider) SyncZoomSlider();
        ApplyLayout();
        CropChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SyncZoomSlider()
    {
        _syncingZoom = true;
        try
        {
            _zoomSlider.Value = _zoom;
            _zoomText.Text = $"{_zoom:0.0}×";
        }
        finally
        {
            _syncingZoom = false;
        }
    }

    private void ApplyLayout()
    {
        if (_sourceWidth <= 0 || _sourceHeight <= 0) return;
        double minDimension = Math.Min(_sourceWidth, _sourceHeight);
        double scale = _viewportSize / minDimension * _zoom;
        double displayedWidth = _sourceWidth * scale;
        double displayedHeight = _sourceHeight * scale;
        double maxOffsetX = Math.Max(0, (displayedWidth - _viewportSize) / 2);
        double maxOffsetY = Math.Max(0, (displayedHeight - _viewportSize) / 2);
        _offsetX = Math.Clamp(_offsetX, -maxOffsetX, maxOffsetX);
        _offsetY = Math.Clamp(_offsetY, -maxOffsetY, maxOffsetY);
        _image.Width = displayedWidth;
        _image.Height = displayedHeight;
        Canvas.SetLeft(_image, _viewportSize / 2 + _offsetX - displayedWidth / 2);
        Canvas.SetTop(_image, _viewportSize / 2 + _offsetY - displayedHeight / 2);
    }

    private void ZoomSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingZoom) return;
        if (Math.Abs(e.NewValue - _zoom) < 0.001) return;
        SetZoom(e.NewValue, syncSlider: false);
    }

    private void Viewport_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_sourceWidth <= 0 || _sourceHeight <= 0) return;
        var point = e.GetCurrentPoint(_viewport);
        if (!point.Properties.IsLeftButtonPressed) return;
        _dragging = true;
        _pointerId = e.Pointer.PointerId;
        _dragStart = point.Position;
        _dragStartOffsetX = _offsetX;
        _dragStartOffsetY = _offsetY;
        _viewport.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Viewport_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || e.Pointer.PointerId != _pointerId) return;
        var position = e.GetCurrentPoint(_viewport).Position;
        _offsetX = _dragStartOffsetX + (position.X - _dragStart.X);
        _offsetY = _dragStartOffsetY + (position.Y - _dragStart.Y);
        ApplyLayout();
        CropChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void Viewport_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || e.Pointer.PointerId != _pointerId) return;
        _dragging = false;
        _viewport.ReleasePointerCapture(e.Pointer);
        CropChanged?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void Viewport_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        CropChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Viewport_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_sourceWidth <= 0 || _sourceHeight <= 0) return;
        int delta = e.GetCurrentPoint(_viewport).Properties.MouseWheelDelta;
        if (delta == 0) return;
        double factor = Math.Pow(1.1, delta / 120.0);
        SetZoom(_zoom * factor, syncSlider: true);
        e.Handled = true;
    }

    private static Brush GetBrush(string key, Color fallback) =>
        Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(fallback);
}
