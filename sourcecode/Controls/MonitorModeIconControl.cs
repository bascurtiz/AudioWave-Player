using System;
using System.Windows;
using System.Windows.Media;
using AudioWavePlayer.Services;

namespace AudioWavePlayer.Controls;

/// <summary>
/// Crisp vector pro-audio monitoring icons:
/// Stereo (interlocked rings), Mono (single centered ring + dot),
/// Mid (filled Venn intersection), Side (filled outer crescents), Swap L/R (opposing arrows).
/// </summary>
public sealed class MonitorModeIconControl : FrameworkElement
{
    public static readonly DependencyProperty ModeProperty =
        DependencyProperty.Register(
            nameof(Mode),
            typeof(MonitorMode),
            typeof(MonitorModeIconControl),
            new FrameworkPropertyMetadata(MonitorMode.Stereo, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        DependencyProperty.Register(
            nameof(Foreground),
            typeof(Brush),
            typeof(MonitorModeIconControl),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public MonitorModeIconControl()
    {
        Width = 16;
        Height = 12;
        IsHitTestVisible = false;
    }

    public MonitorMode Mode
    {
        get => (MonitorMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 6 || h < 6)
        {
            return;
        }

        var fg = Foreground ?? Brushes.White;
        var cx = w * 0.5;
        var cy = h * 0.5;
        var r = Math.Min(h * 0.38, w * 0.27);
        var sep = r * 0.62;

        switch (Mode)
        {
            case MonitorMode.Stereo:
            {
                var pen = new Pen(fg, 1.35);
                dc.DrawEllipse(null, pen, new Point(cx - sep, cy), r, r);
                dc.DrawEllipse(null, pen, new Point(cx + sep, cy), r, r);
                break;
            }

            case MonitorMode.Mono:
            {
                var monoR = r * 1.05;
                var pen = new Pen(fg, 1.4);
                dc.DrawEllipse(null, pen, new Point(cx, cy), monoR, monoR);
                dc.DrawEllipse(fg, null, new Point(cx, cy), monoR * 0.32, monoR * 0.32);
                break;
            }

            case MonitorMode.Mid:
            {
                var left = new EllipseGeometry(new Point(cx - sep, cy), r, r);
                var right = new EllipseGeometry(new Point(cx + sep, cy), r, r);
                var dimBrush = CreateDimBrush(fg, 0.38);
                var dimPen = new Pen(dimBrush, 1.15);
                dc.DrawGeometry(null, dimPen, left);
                dc.DrawGeometry(null, dimPen, right);

                var midGeo = new CombinedGeometry(GeometryCombineMode.Intersect, left, right);
                dc.DrawGeometry(fg, new Pen(fg, 0.4), midGeo);
                break;
            }

            case MonitorMode.Side:
            {
                var left = new EllipseGeometry(new Point(cx - sep, cy), r, r);
                var right = new EllipseGeometry(new Point(cx + sep, cy), r, r);
                var sideGeo = new CombinedGeometry(GeometryCombineMode.Xor, left, right);
                dc.DrawGeometry(fg, null, sideGeo);

                var dimBrush = CreateDimBrush(fg, 0.38);
                var dimPen = new Pen(dimBrush, 1.05);
                dc.DrawGeometry(null, dimPen, left);
                dc.DrawGeometry(null, dimPen, right);
                break;
            }

            case MonitorMode.SwapLR:
            {
                var pen = new Pen(fg, 1.25)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                var x1 = cx - w * 0.34;
                var x2 = cx + w * 0.34;
                var yTop = cy - h * 0.22;
                var yBot = cy + h * 0.22;
                var ah = Math.Min(2.4, h * 0.22);

                // Top arrow pointing right ->
                dc.DrawLine(pen, new Point(x1, yTop), new Point(x2, yTop));
                dc.DrawLine(pen, new Point(x2 - ah, yTop - ah * 0.85), new Point(x2, yTop));
                dc.DrawLine(pen, new Point(x2 - ah, yTop + ah * 0.85), new Point(x2, yTop));

                // Bottom arrow pointing left <-
                dc.DrawLine(pen, new Point(x2, yBot), new Point(x1, yBot));
                dc.DrawLine(pen, new Point(x1 + ah, yBot - ah * 0.85), new Point(x1, yBot));
                dc.DrawLine(pen, new Point(x1 + ah, yBot + ah * 0.85), new Point(x1, yBot));
                break;
            }
        }
    }

    private static Brush CreateDimBrush(Brush source, double opacity)
    {
        if (source is SolidColorBrush scb)
        {
            var c = scb.Color;
            var b = new SolidColorBrush(Color.FromArgb((byte)(c.A * opacity), c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        var clone = source.Clone();
        clone.Opacity = opacity;
        return clone;
    }
}
