using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioWavePlayer.Controls;

/// <summary>
/// Pro-studio bipolar/unipolar rotary knob control (vertical/horizontal drag, Shift fine drag,
/// mouse wheel, double-click or right-click to reset to center).
/// </summary>
public sealed class RotaryKnobControl : FrameworkElement
{
    private const double MinAngleDeg = -135.0;
    private const double MaxAngleDeg = 135.0;
    private const double SweepDeg = MaxAngleDeg - MinAngleDeg; // 270 deg

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value),
            typeof(double),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(
                0.0,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender,
                null,
                CoerceValue));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(
            nameof(Minimum),
            typeof(double),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(-50.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(
            nameof(Maximum),
            typeof(double),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(50.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DefaultValueProperty =
        DependencyProperty.Register(
            nameof(DefaultValue),
            typeof(double),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsBipolarProperty =
        DependencyProperty.Register(
            nameof(IsBipolar),
            typeof(bool),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(
            nameof(IsDarkTheme),
            typeof(bool),
            typeof(RotaryKnobControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(
            nameof(Step),
            typeof(double),
            typeof(RotaryKnobControl),
            new PropertyMetadata(1.0));

    public static readonly DependencyProperty CoarseStepProperty =
        DependencyProperty.Register(
            nameof(CoarseStep),
            typeof(double),
            typeof(RotaryKnobControl),
            new PropertyMetadata(5.0));

    private static readonly SolidColorBrush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x3D)));
    private static readonly SolidColorBrush AccentHoverBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x94, 0x5E)));

    private static readonly SolidColorBrush DarkTrackBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2B, 0x32, 0x3E)));
    private static readonly SolidColorBrush LightTrackBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xCA, 0xD3, 0xDE)));

    private static readonly SolidColorBrush DarkTickBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x63, 0x6F, 0x82)));
    private static readonly SolidColorBrush LightTickBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x88, 0x95, 0xA6)));

    private static readonly SolidColorBrush DarkRimBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x46, 0x51, 0x64)));
    private static readonly SolidColorBrush LightRimBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xA6, 0xB2, 0xC1)));

    private static readonly SolidColorBrush DarkNeutralPointerBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD6, 0xDF, 0xEA)));
    private static readonly SolidColorBrush LightNeutralPointerBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x36, 0x41, 0x4F)));

    private static readonly LinearGradientBrush DarkCapBrush = Freeze(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        [
            new GradientStop(Color.FromRgb(0x2F, 0x36, 0x42), 0.0),
            new GradientStop(Color.FromRgb(0x1B, 0x1F, 0x27), 1.0)
        ]
    });

    private static readonly LinearGradientBrush LightCapBrush = Freeze(new LinearGradientBrush
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(0, 1),
        GradientStops =
        [
            new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0.0),
            new GradientStop(Color.FromRgb(0xE0, 0xE6, 0xEE), 1.0)
        ]
    });

    private bool _isDragging;
    private bool _isHovering;
    private Point _dragStartPoint;
    private double _dragStartValue;

    public RotaryKnobControl()
    {
        Width = 28;
        Height = 28;
        Cursor = Cursors.Hand;
        Focusable = false;
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double DefaultValue
    {
        get => (double)GetValue(DefaultValueProperty);
        set => SetValue(DefaultValueProperty, value);
    }

    public bool IsBipolar
    {
        get => (bool)GetValue(IsBipolarProperty);
        set => SetValue(IsBipolarProperty, value);
    }

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public double CoarseStep
    {
        get => (double)GetValue(CoarseStepProperty);
        set => SetValue(CoarseStepProperty, value);
    }

    private static object CoerceValue(DependencyObject d, object baseValue)
    {
        var knob = (RotaryKnobControl)d;
        var val = (double)baseValue;
        return Math.Clamp(val, knob.Minimum, knob.Maximum);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _isHovering = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _isHovering = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        if (e.ClickCount >= 2)
        {
            SetCurrentValue(ValueProperty, DefaultValue);
            e.Handled = true;
            return;
        }

        _isDragging = true;
        _dragStartPoint = e.GetPosition(this);
        _dragStartValue = Value;
        CaptureMouse();
        Cursor = Cursors.SizeNS;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var dy = _dragStartPoint.Y - pos.Y;
        var dx = pos.X - _dragStartPoint.X;
        var combinedDeltaPx = dy + dx * 0.45;

        var range = Math.Max(0.0001, Maximum - Minimum);
        var pixelsForFullRange = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 420.0 : 130.0;
        var raw = Math.Clamp(_dragStartValue + (combinedDeltaPx / pixelsForFullRange) * range, Minimum, Maximum);
        var step = Math.Max(0.01, Step);
        var snapped = Math.Round(raw / step) * step;

        SetCurrentValue(ValueProperty, Math.Clamp(snapped, Minimum, Maximum));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Hand;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        SetCurrentValue(ValueProperty, DefaultValue);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? CoarseStep : Step;
        var next = Math.Clamp(Value + (e.Delta > 0 ? step : -step), Minimum, Maximum);
        SetCurrentValue(ValueProperty, next);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 8 || h < 8)
        {
            return;
        }

        // Transparent hit-test backdrop so the full square is draggable
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var cx = w * 0.5;
        var cy = h * 0.5 + 0.5;
        var half = Math.Min(w, h) * 0.5;
        var trackRadius = Math.Max(4.0, half - 2.3);
        var capRadius = Math.Max(3.0, trackRadius - 3.6);

        var range = Math.Max(0.0001, Maximum - Minimum);
        var norm = Math.Clamp((Value - Minimum) / range, 0.0, 1.0);
        var valueAngle = MinAngleDeg + norm * SweepDeg;

        var defaultNorm = Math.Clamp((DefaultValue - Minimum) / range, 0.0, 1.0);
        var centerAngle = MinAngleDeg + defaultNorm * SweepDeg;

        var isNonDefault = Math.Abs(Value - DefaultValue) > 0.05;
        var isDark = IsDarkTheme;

        // 1. Center detent tick at 12 o'clock (bipolar reference)
        if (IsBipolar)
        {
            var tickPen = new Pen(isDark ? DarkTickBrush : LightTickBrush, 1.2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            var p1 = AngleToPoint(cx, cy, trackRadius + 1.8, centerAngle);
            var p2 = AngleToPoint(cx, cy, trackRadius + 0.2, centerAngle);
            dc.DrawLine(tickPen, p1, p2);
        }

        // 2. Background 270° track arc
        var trackPen = new Pen(isDark ? DarkTrackBrush : LightTrackBrush, 2.3)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        DrawArc(dc, trackPen, cx, cy, trackRadius, MinAngleDeg, MaxAngleDeg);

        // 3. Active value arc
        var activeBrush = (_isHovering || _isDragging) ? AccentHoverBrush : AccentBrush;
        var activePen = new Pen(activeBrush, 2.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var arcStart = IsBipolar ? centerAngle : MinAngleDeg;
        if (Math.Abs(valueAngle - arcStart) >= 0.5)
        {
            DrawArc(dc, activePen, cx, cy, trackRadius, arcStart, valueAngle);
        }

        // 4. Inner machined dial cap
        var rimBrush = (_isDragging || _isHovering)
            ? activeBrush
            : (isDark ? DarkRimBrush : LightRimBrush);
        var rimPen = new Pen(rimBrush, 1.05);
        dc.DrawEllipse(isDark ? DarkCapBrush : LightCapBrush, rimPen, new Point(cx, cy), capRadius, capRadius);

        // 5. Pointer indicator notch
        var pointerBrush = (isNonDefault || _isDragging || _isHovering)
            ? activeBrush
            : (isDark ? DarkNeutralPointerBrush : LightNeutralPointerBrush);
        var pointerPen = new Pen(pointerBrush, 1.75)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var innerPt = AngleToPoint(cx, cy, capRadius * 0.24, valueAngle);
        var outerPt = AngleToPoint(cx, cy, capRadius * 0.84, valueAngle);
        dc.DrawLine(pointerPen, innerPt, outerPt);
    }

    private static Point AngleToPoint(double cx, double cy, double radius, double angleDeg)
    {
        var rad = (angleDeg - 90.0) * (Math.PI / 180.0);
        return new Point(cx + radius * Math.Cos(rad), cy + radius * Math.Sin(rad));
    }

    private static void DrawArc(DrawingContext dc, Pen pen, double cx, double cy, double radius, double startDeg, double endDeg)
    {
        var sweep = endDeg - startDeg;
        if (Math.Abs(sweep) < 0.2)
        {
            return;
        }

        var startPt = AngleToPoint(cx, cy, radius, startDeg);
        var endPt = AngleToPoint(cx, cy, radius, endDeg);
        var isLargeArc = Math.Abs(sweep) > 180.0;
        var direction = sweep > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(startPt, isFilled: false, isClosed: false);
            ctx.ArcTo(endPt, new Size(radius, radius), 0.0, isLargeArc, direction, isStroked: true, isSmoothJoin: false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
