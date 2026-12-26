using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AudioWavePlayer.Controls;

public enum SoundFieldDisplayMode
{
    PolarSample,
    PolarLevel,
    Lissajous
}

/// <summary>
/// Studio stereo Sound Field analyzer (Polar Sample cloud, Polar Level envelope, Lissajous scope)
/// with vertical Phase Correlation meter (+1 / 0 / -1) and horizontal L/R Stereo Balance indicator.
/// </summary>
public sealed class SoundFieldControl : FrameworkElement
{
    public const int StereoSampleCount = 2048;
    private const int PolarSectorCount = 90;
    private const float InvSqrt2 = 0.70710678f;

    public float[] LeftScratchBuffer { get; } = new float[StereoSampleCount];
    public float[] RightScratchBuffer { get; } = new float[StereoSampleCount];

    private SoundFieldDisplayMode _mode = SoundFieldDisplayMode.PolarSample;
    private WriteableBitmap? _phosphorBitmap;
    private float[] _phosphor = [];
    private uint[] _pixelBuffer = [];
    private int _bitmapW;
    private int _bitmapH;

    private readonly float[] _sectorLevels = new float[PolarSectorCount];
    private readonly float[] _sectorTarget = new float[PolarSectorCount];

    private double _smoothedCorrelation;
    private double _smoothedBalance;
    private bool _hasSignal;

    private Rect _polarSamplePillRect;
    private Rect _polarLevelPillRect;
    private Rect _lissajousPillRect;
    private SoundFieldDisplayMode? _hoveredMode;

    private readonly Typeface _uiTypeface = new("Segoe UI");
    private readonly Typeface _monoTypeface = new("Consolas");

    private readonly SolidColorBrush _darkBg = FrozenBrush(19, 22, 27);           // #13161B
    private readonly SolidColorBrush _lightBg = FrozenBrush(239, 242, 246);       // #EFF2F6
    private readonly SolidColorBrush _darkBorder = FrozenBrush(37, 42, 51);
    private readonly SolidColorBrush _lightBorder = FrozenBrush(203, 211, 223);
    private readonly SolidColorBrush _darkTitle = FrozenBrush(226, 232, 240);
    private readonly SolidColorBrush _lightTitle = FrozenBrush(28, 36, 48);
    private readonly SolidColorBrush _darkLabel = FrozenBrush(142, 152, 166);
    private readonly SolidColorBrush _lightLabel = FrozenBrush(88, 100, 116);
    private readonly SolidColorBrush _darkArcStroke = FrozenBrush(66, 74, 88);
    private readonly SolidColorBrush _lightArcStroke = FrozenBrush(156, 168, 184);
    private readonly SolidColorBrush _darkGuideStroke = FrozenBrush(46, 52, 64);
    private readonly SolidColorBrush _lightGuideStroke = FrozenBrush(192, 202, 214);
    private readonly SolidColorBrush _darkBtnBg = FrozenBrush(38, 42, 50);        // #262A32 (matches ControlBackground)
    private readonly SolidColorBrush _lightBtnBg = FrozenBrush(242, 244, 247);    // #F2F4F7
    private readonly SolidColorBrush _darkBtnHoverBg = FrozenBrush(48, 54, 66);
    private readonly SolidColorBrush _lightBtnHoverBg = FrozenBrush(232, 238, 246);
    private readonly SolidColorBrush _darkBtnBorder = FrozenBrush(46, 51, 62);    // #2E333E (matches BrowserDividerBrush)
    private readonly SolidColorBrush _lightBtnBorder = FrozenBrush(200, 209, 220);// #C8D1DC
    private readonly SolidColorBrush _accentOrange = FrozenBrush(255, 122, 61);   // #FF7A3D (matches AccentBrush)
    private readonly SolidColorBrush _activeOrangeFillDark = FrozenBrush(49, 40, 36);
    private readonly SolidColorBrush _activeOrangeFillLight = FrozenBrush(255, 241, 234);
    private readonly SolidColorBrush _corrGoodBrush = FrozenBrush(255, 122, 61);  // #FF7A3D
    private readonly SolidColorBrush _corrWarnBrush = FrozenBrush(232, 184, 72);
    private readonly SolidColorBrush _corrBadBrush = FrozenBrush(229, 72, 77);
    private readonly SolidColorBrush _polarLevelFillDark = FrozenAlphaBrush(95, 198, 216, 236);
    private readonly SolidColorBrush _polarLevelStrokeDark = FrozenBrush(232, 240, 248);
    private readonly SolidColorBrush _polarLevelFillLight = FrozenAlphaBrush(88, 56, 86, 122);
    private readonly SolidColorBrush _polarLevelStrokeLight = FrozenBrush(44, 68, 98);

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(SoundFieldControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public SoundFieldDisplayMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            ClearPhosphor();
            InvalidateVisual();
        }
    }

    public SoundFieldControl()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        Cursor = Cursors.Arrow;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeave += OnMouseLeave;
    }

    public void Reset()
    {
        _hasSignal = false;
        _smoothedCorrelation = 0;
        _smoothedBalance = 0;
        Array.Clear(_sectorLevels);
        ClearPhosphor();
        InvalidateVisual();
    }

    public void UpdateFromStereoSamples(float[] left, float[] right, bool isPlaying)
    {
        var count = Math.Min(left.Length, right.Length);
        if (count <= 0)
        {
            return;
        }

        if (!isPlaying)
        {
            DecayVisuals();
            InvalidateVisual();
            return;
        }

        // Compute phase correlation and L/R stereo balance over the current window
        double sumL2 = 0, sumR2 = 0, sumLR = 0;
        for (var i = 0; i < count; i++)
        {
            double l = left[i];
            double r = right[i];
            sumL2 += l * l;
            sumR2 += r * r;
            sumLR += l * r;
        }

        var rmsL = Math.Sqrt(sumL2 / count);
        var rmsR = Math.Sqrt(sumR2 / count);
        var totalEnergy = rmsL + rmsR;
        if (totalEnergy > 1e-5)
        {
            _hasSignal = true;
            var denom = Math.Sqrt(sumL2 * sumR2);
            var corr = denom > 1e-12 ? Math.Clamp(sumLR / denom, -1.0, 1.0) : 0.0;
            var bal = Math.Clamp((rmsR - rmsL) / totalEnergy, -1.0, 1.0);
            _smoothedCorrelation = _smoothedCorrelation * 0.82 + corr * 0.18;
            _smoothedBalance = _smoothedBalance * 0.84 + bal * 0.16;
        }
        else
        {
            _smoothedCorrelation *= 0.92;
            _smoothedBalance *= 0.92;
        }

        if (_mode == SoundFieldDisplayMode.PolarLevel)
        {
            UpdatePolarLevelSectors(left, right, count);
        }
        else
        {
            EnsurePhosphorBuffer();
            if (_bitmapW > 4 && _bitmapH > 4)
            {
                if (_mode == SoundFieldDisplayMode.PolarSample)
                {
                    PlotPolarSample(left, right, count);
                }
                else
                {
                    PlotLissajous(left, right, count);
                }

                FlushPhosphorToBitmap();
            }
        }

        InvalidateVisual();
    }

    private void DecayVisuals()
    {
        var any = false;
        for (var i = 0; i < _sectorLevels.Length; i++)
        {
            if (_sectorLevels[i] > 0.002f)
            {
                _sectorLevels[i] *= 0.85f;
                any = true;
            }
            else
            {
                _sectorLevels[i] = 0f;
            }
        }

        if (_phosphor.Length > 0)
        {
            for (var i = 0; i < _phosphor.Length; i++)
            {
                if (_phosphor[i] > 0.004f)
                {
                    _phosphor[i] *= 0.82f;
                    any = true;
                }
                else
                {
                    _phosphor[i] = 0f;
                }
            }

            if (any)
            {
                FlushPhosphorToBitmap();
            }
        }

        _smoothedCorrelation *= 0.90;
        _smoothedBalance *= 0.90;
        if (!any)
        {
            _hasSignal = false;
        }
    }

    private void UpdatePolarLevelSectors(float[] left, float[] right, int count)
    {
        Array.Clear(_sectorTarget);

        for (var i = 0; i < count; i++)
        {
            var l = left[i];
            var r = right[i];
            var mid = (l + r) * InvSqrt2;
            var side = (r - l) * InvSqrt2;

            // Fold lower half into upper semicircle preserving L/R stereo orientation
            if (mid < 0f)
            {
                mid = -mid;
                side = -side;
            }

            var amp = MathF.Sqrt(mid * mid + side * side);
            if (amp < 1e-4f)
            {
                continue;
            }

            // Angle: 0 = far right (+side), PI/2 = center (+mid), PI = far left (-side)
            var angle = MathF.Atan2(mid, side);
            var sector = Math.Clamp((int)((angle / MathF.PI) * (PolarSectorCount - 1)), 0, PolarSectorCount - 1);
            var radial = MathF.Min(0.98f, MathF.Pow(amp, 0.52f) * 1.12f);
            if (radial > _sectorTarget[sector])
            {
                _sectorTarget[sector] = radial;
            }
        }

        // Light angular smoothing across adjacent sectors + temporal attack/release
        for (var s = 0; s < PolarSectorCount; s++)
        {
            var prev = s > 0 ? _sectorTarget[s - 1] : _sectorTarget[s];
            var next = s < PolarSectorCount - 1 ? _sectorTarget[s + 1] : _sectorTarget[s];
            var smoothTarget = _sectorTarget[s] * 0.6f + (prev + next) * 0.2f;
            var cur = _sectorLevels[s];
            _sectorLevels[s] = smoothTarget > cur
                ? cur + (smoothTarget - cur) * 0.42f
                : cur + (smoothTarget - cur) * 0.14f;
        }
    }

    private void PlotPolarSample(float[] left, float[] right, int count)
    {
        // Smooth phosphor decay for the signature starry persistence cloud
        for (var i = 0; i < _phosphor.Length; i++)
        {
            var v = _phosphor[i] * 0.84f;
            _phosphor[i] = v < 0.005f ? 0f : v;
        }

        var w = _bitmapW;
        var h = _bitmapH;
        var cx = w * 0.5f;
        var cy = h - 1.5f;
        var radius = MathF.Min(cx - 2f, h - 3f);
        if (radius <= 4f) return;

        for (var i = 0; i < count; i++)
        {
            var l = left[i];
            var r = right[i];
            var mid = (l + r) * InvSqrt2;
            var side = (r - l) * InvSqrt2;
            if (mid < 0f)
            {
                mid = -mid;
                side = -side;
            }

            var amp = MathF.Sqrt(mid * mid + side * side);
            if (amp < 0.0008f)
            {
                continue;
            }

            // Perceptual compression so both quiet stereo ambience and loud transients are clearly visible
            var rNorm = MathF.Min(0.985f, MathF.Pow(amp, 0.56f) * 1.12f);
            var invAmp = 1.0f / amp;
            var cosA = side * invAmp;
            var sinA = mid * invAmp;

            var px = (int)(cx + cosA * radius * rNorm);
            var py = (int)(cy - sinA * radius * rNorm);
            if ((uint)px < (uint)w && (uint)py < (uint)h)
            {
                var idx = py * w + px;
                var next = _phosphor[idx] + 0.34f;
                _phosphor[idx] = next > 1.0f ? 1.0f : next;

                // Subtle 1px bloom on dense core
                if (px > 0 && px < w - 1 && py > 0 && py < h - 1)
                {
                    _phosphor[idx - 1] = MathF.Min(1.0f, _phosphor[idx - 1] + 0.045f);
                    _phosphor[idx + 1] = MathF.Min(1.0f, _phosphor[idx + 1] + 0.045f);
                    _phosphor[idx - w] = MathF.Min(1.0f, _phosphor[idx - w] + 0.045f);
                    _phosphor[idx + w] = MathF.Min(1.0f, _phosphor[idx + w] + 0.045f);
                }
            }
        }
    }

    private void PlotLissajous(float[] left, float[] right, int count)
    {
        for (var i = 0; i < _phosphor.Length; i++)
        {
            var v = _phosphor[i] * 0.78f;
            _phosphor[i] = v < 0.005f ? 0f : v;
        }

        var w = _bitmapW;
        var h = _bitmapH;
        var cx = w * 0.5f;
        var cy = h * 0.52f;
        var scale = MathF.Min(w * 0.44f, h * 0.44f);
        if (scale <= 4f) return;

        var hasPrev = false;
        int prevX = 0, prevY = 0;

        for (var i = 0; i < count; i++)
        {
            var l = left[i];
            var r = right[i];
            var side = (r - l) * InvSqrt2; // horizontal (+right)
            var mid = (l + r) * InvSqrt2;  // vertical (+up)

            var px = (int)MathF.Round(cx + Math.Clamp(side * 1.15f, -1f, 1f) * scale);
            var py = (int)MathF.Round(cy - Math.Clamp(mid * 1.15f, -1f, 1f) * scale);

            if (hasPrev)
            {
                DrawPhosphorLine(prevX, prevY, px, py, w, h, 0.24f);
            }
            else if ((uint)px < (uint)w && (uint)py < (uint)h)
            {
                _phosphor[py * w + px] = MathF.Min(1f, _phosphor[py * w + px] + 0.28f);
            }

            prevX = px;
            prevY = py;
            hasPrev = true;
        }
    }

    private void DrawPhosphorLine(int x0, int y0, int x1, int y1, int w, int h, float intensity)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (steps == 0)
        {
            if ((uint)x0 < (uint)w && (uint)y0 < (uint)h)
            {
                var idx = y0 * w + x0;
                _phosphor[idx] = MathF.Min(1f, _phosphor[idx] + intensity);
            }
            return;
        }

        // Cap long outlier jumps to keep drawing ultra-fast
        steps = Math.Min(steps, 64);
        var xInc = dx / (float)steps;
        var yInc = dy / (float)steps;
        float x = x0, y = y0;
        for (var s = 0; s <= steps; s++)
        {
            var ix = (int)x;
            var iy = (int)y;
            if ((uint)ix < (uint)w && (uint)iy < (uint)h)
            {
                var idx = iy * w + ix;
                var next = _phosphor[idx] + intensity;
                _phosphor[idx] = next > 1f ? 1f : next;
            }

            x += xInc;
            y += yInc;
        }
    }

    private void EnsurePhosphorBuffer()
    {
        var (_, _, radius) = GetArcGeometry(ActualWidth, ActualHeight);
        var targetW = Math.Clamp((int)Math.Round(radius * 2.0), 120, 760);
        var targetH = Math.Clamp((int)Math.Round(radius), 60, 380);
        if (_phosphorBitmap is not null && _bitmapW == targetW && _bitmapH == targetH)
        {
            return;
        }

        _bitmapW = targetW;
        _bitmapH = targetH;
        _phosphor = new float[targetW * targetH];
        _pixelBuffer = new uint[targetW * targetH];
        _phosphorBitmap = new WriteableBitmap(targetW, targetH, 96, 96, PixelFormats.Pbgra32, null);
    }

    private void ClearPhosphor()
    {
        if (_phosphor.Length > 0)
        {
            Array.Clear(_phosphor);
            FlushPhosphorToBitmap();
        }
    }

    private void FlushPhosphorToBitmap()
    {
        if (_phosphorBitmap is null || _bitmapW <= 0 || _bitmapH <= 0)
        {
            return;
        }

        var dark = IsDarkTheme;
        var len = _phosphor.Length;
        for (var i = 0; i < len; i++)
        {
            var v = _phosphor[i];
            if (v <= 0.005f)
            {
                _pixelBuffer[i] = 0;
                continue;
            }

            // Crisp silver-white phosphor on dark background, deep slate-blue ink on light background
            var gamma = MathF.Pow(MathF.Min(1f, v), 0.72f);
            var a = (byte)Math.Clamp((int)(gamma * 245f), 0, 255);
            if (dark)
            {
                // Premultiplied BGRA: cool bright white/silver (R=236, G=242, B=250)
                var r = (byte)(236 * a / 255);
                var g = (byte)(242 * a / 255);
                var b = (byte)(250 * a / 255);
                _pixelBuffer[i] = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
            }
            else
            {
                var r = (byte)(36 * a / 255);
                var g = (byte)(58 * a / 255);
                var b = (byte)(92 * a / 255);
                _pixelBuffer[i] = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
            }
        }

        _phosphorBitmap.WritePixels(new Int32Rect(0, 0, _bitmapW, _bitmapH), _pixelBuffer, _bitmapW * 4, 0);
    }

    private static (double Cx, double Cy, double Radius) GetArcGeometry(double width, double height)
    {
        var topMargin = 28.0;
        var bottomMargin = 46.0;
        var sideMargin = 54.0;
        var availW = Math.Max(40, width - sideMargin * 2);
        var availH = Math.Max(30, height - topMargin - bottomMargin);
        var radius = Math.Min(availW * 0.5, availH);
        var cx = width * 0.5;
        var cy = topMargin + (availH + radius) * 0.5;
        return (cx, cy, radius);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 8 || h <= 8)
        {
            return;
        }

        var fullRect = new Rect(0, 0, w, h);
        var dark = IsDarkTheme;
        dc.DrawRectangle(dark ? _darkBg : _lightBg, new Pen(dark ? _darkBorder : _lightBorder, 1), fullRect);

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Top title: "Sound Field"
        var titleFt = new FormattedText(
            "Sound Field",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _uiTypeface,
            12.5,
            dark ? _darkTitle : _lightTitle,
            dpi);
        dc.DrawText(titleFt, new Point((w - titleFt.Width) * 0.5, 6));

        var (cx, cy, radius) = GetArcGeometry(w, h);
        var arcPen = new Pen(dark ? _darkArcStroke : _lightArcStroke, 1.1);
        var guidePen = new Pen(dark ? _darkGuideStroke : _lightGuideStroke, 1.0);

        if (_mode == SoundFieldDisplayMode.Lissajous)
        {
            DrawLissajousReticleAndScope(dc, cx, cy, radius, arcPen, guidePen, dpi);
        }
        else
        {
            DrawPolarReticleAndData(dc, cx, cy, radius, arcPen, guidePen, dpi);
        }

        DrawBalanceIndicator(dc, cx, cy, radius);
        DrawCorrelationMeter(dc, w, cx, cy, radius, dpi);
        DrawModeSelectorPill(dc, w, h, dpi);
    }

    private void DrawPolarReticleAndData(DrawingContext dc, double cx, double cy, double radius, Pen arcPen, Pen guidePen, double dpi)
    {
        // Build semicircle clip geometry
        var semiGeom = new StreamGeometry();
        using (var ctx = semiGeom.Open())
        {
            ctx.BeginFigure(new Point(cx - radius, cy), true, true);
            ctx.ArcTo(
                new Point(cx + radius, cy),
                new Size(radius, radius),
                0,
                isLargeArc: false,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
            ctx.LineTo(new Point(cx - radius, cy), true, false);
        }
        semiGeom.Freeze();

        // 1. Guide lines inside semicircle (L 45° and R 45° diagonals)
        var diag = radius * InvSqrt2;
        dc.DrawLine(guidePen, new Point(cx, cy), new Point(cx - diag, cy - diag));
        dc.DrawLine(guidePen, new Point(cx, cy), new Point(cx + diag, cy - diag));

        // 2. Active visualization clipped cleanly to semicircle
        dc.PushClip(semiGeom);
        if (_mode == SoundFieldDisplayMode.PolarSample)
        {
            if (_phosphorBitmap is not null)
            {
                var dest = new Rect(cx - radius, cy - radius, radius * 2.0, radius);
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
                dc.DrawImage(_phosphorBitmap, dest);
            }
        }
        else if (_mode == SoundFieldDisplayMode.PolarLevel)
        {
            DrawPolarLevelFan(dc, cx, cy, radius);
        }
        dc.Pop();

        // 3. Outer semicircle arc & baseline
        dc.DrawGeometry(null, arcPen, semiGeom);

        // 4. L / R labels under endpoints
        var labelBrush = IsDarkTheme ? _darkLabel : _lightLabel;
        var ftL = new FormattedText("L", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _uiTypeface, 10.5, labelBrush, dpi);
        var ftR = new FormattedText("R", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _uiTypeface, 10.5, labelBrush, dpi);
        dc.DrawText(ftL, new Point(cx - radius - ftL.Width * 0.3, cy + 4));
        dc.DrawText(ftR, new Point(cx + radius - ftR.Width * 0.7, cy + 4));
    }

    private void DrawPolarLevelFan(DrawingContext dc, double cx, double cy, double radius)
    {
        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(new Point(cx, cy), isFilled: true, isClosed: true);
            for (var s = 0; s < PolarSectorCount; s++)
            {
                var angle = Math.PI * s / (PolarSectorCount - 1);
                var r = _sectorLevels[s] * radius;
                var px = cx + Math.Cos(angle) * r;
                var py = cy - Math.Sin(angle) * r;
                ctx.LineTo(new Point(px, py), isStroked: true, isSmoothJoin: true);
            }
        }
        geom.Freeze();

        var fill = IsDarkTheme ? _polarLevelFillDark : _polarLevelFillLight;
        var stroke = new Pen(IsDarkTheme ? _polarLevelStrokeDark : _polarLevelStrokeLight, 1.3);
        dc.DrawGeometry(fill, stroke, geom);
    }

    private void DrawLissajousReticleAndScope(DrawingContext dc, double cx, double cy, double radius, Pen arcPen, Pen guidePen, double dpi)
    {
        // Semicircle outer boundary + internal diamond/crosshair for Lissajous readability
        var boxRect = new Rect(cx - radius, cy - radius, radius * 2.0, radius);
        var scopeCenterY = cy - radius * 0.48;
        var scopeR = radius * 0.46;

        dc.DrawEllipse(null, arcPen, new Point(cx, scopeCenterY), scopeR, scopeR);
        var diag = scopeR * InvSqrt2;
        dc.DrawLine(guidePen, new Point(cx - diag, scopeCenterY + diag), new Point(cx + diag, scopeCenterY - diag));
        dc.DrawLine(guidePen, new Point(cx + diag, scopeCenterY + diag), new Point(cx - diag, scopeCenterY - diag));
        dc.DrawLine(guidePen, new Point(cx, scopeCenterY - scopeR), new Point(cx, scopeCenterY + scopeR));
        dc.DrawLine(guidePen, new Point(cx - scopeR, scopeCenterY), new Point(cx + scopeR, scopeCenterY));

        if (_phosphorBitmap is not null)
        {
            dc.PushClip(new EllipseGeometry(new Point(cx, scopeCenterY), scopeR, scopeR));
            dc.DrawImage(_phosphorBitmap, boxRect);
            dc.Pop();
        }

        // Baseline & L / R labels
        dc.DrawLine(arcPen, new Point(cx - radius, cy), new Point(cx + radius, cy));
        var labelBrush = IsDarkTheme ? _darkLabel : _lightLabel;
        var ftL = new FormattedText("L", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _uiTypeface, 10.5, labelBrush, dpi);
        var ftR = new FormattedText("R", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _uiTypeface, 10.5, labelBrush, dpi);
        dc.DrawText(ftL, new Point(cx - diag - ftL.Width - 6, scopeCenterY - diag - 6));
        dc.DrawText(ftR, new Point(cx + diag + 6, scopeCenterY - diag - 6));
    }

    private void DrawBalanceIndicator(DrawingContext dc, double cx, double cy, double radius)
    {
        // Crisp horizontal stereo balance tick just below the baseline (matching screenshot)
        var bx = cx + Math.Clamp(_smoothedBalance, -1.0, 1.0) * radius;
        var brush = _hasSignal ? _corrGoodBrush : (IsDarkTheme ? _darkArcStroke : _lightArcStroke);
        dc.DrawRectangle(brush, null, new Rect(bx - 1.5, cy + 2, 3, 5));
    }

    private void DrawCorrelationMeter(DrawingContext dc, double width, double cx, double cy, double radius, double dpi)
    {
        var meterX = Math.Min(width - 26, cx + radius + 24);
        var topY = cy - radius;
        var botY = cy;
        var midY = (topY + botY) * 0.5;
        if (botY - topY < 30) return;

        var pen = new Pen(IsDarkTheme ? _darkArcStroke : _lightArcStroke, 1.0);
        dc.DrawLine(pen, new Point(meterX, topY), new Point(meterX, botY));

        var labelBrush = IsDarkTheme ? _darkLabel : _lightLabel;
        var ftPlus = new FormattedText("+1", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _monoTypeface, 10, labelBrush, dpi);
        var ftZero = new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _monoTypeface, 10, labelBrush, dpi);
        var ftMinus = new FormattedText("-1", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _monoTypeface, 10, labelBrush, dpi);

        dc.DrawText(ftPlus, new Point(meterX + 6, topY - 4));
        dc.DrawText(ftZero, new Point(meterX + 8, midY - ftZero.Height * 0.5));
        dc.DrawText(ftMinus, new Point(meterX + 6, botY - ftMinus.Height + 3));

        // Indicator dot along meter (+1 top, 0 mid, -1 bottom)
        var normCorr = Math.Clamp((_smoothedCorrelation + 1.0) * 0.5, 0.0, 1.0);
        var dotY = botY - normCorr * (botY - topY);
        var dotBrush = !_hasSignal
            ? (IsDarkTheme ? _darkArcStroke : _lightArcStroke)
            : _smoothedCorrelation >= 0.2
                ? _corrGoodBrush
                : _smoothedCorrelation >= 0.0
                    ? _corrWarnBrush
                    : _corrBadBrush;

        dc.DrawRectangle(dotBrush, null, new Rect(meterX + 2, dotY - 2, 4, 4));
    }

    private void DrawModeSelectorPill(DrawingContext dc, double width, double height, double dpi)
    {
        const double segW = 88;
        const double btnH = 22;
        const double gap = 5;
        var totalW = segW * 3 + gap * 2;
        var x0 = Math.Round((width - totalW) * 0.5);
        var y0 = Math.Round(height - btnH - 8);

        _polarSamplePillRect = new Rect(x0, y0, segW, btnH);
        _polarLevelPillRect = new Rect(x0 + segW + gap, y0, segW, btnH);
        _lissajousPillRect = new Rect(x0 + (segW + gap) * 2, y0, segW, btnH);

        DrawModeButton(dc, _polarSamplePillRect, "Polar Sample", SoundFieldDisplayMode.PolarSample, dpi);
        DrawModeButton(dc, _polarLevelPillRect, "Polar Level", SoundFieldDisplayMode.PolarLevel, dpi);
        DrawModeButton(dc, _lissajousPillRect, "Lissajous", SoundFieldDisplayMode.Lissajous, dpi);
    }

    private void DrawModeButton(DrawingContext dc, Rect rect, string text, SoundFieldDisplayMode mode, double dpi)
    {
        var dark = IsDarkTheme;
        var active = _mode == mode;
        var hovered = _hoveredMode == mode;

        var fill = active
            ? (dark ? _activeOrangeFillDark : _activeOrangeFillLight)
            : hovered
                ? (dark ? _darkBtnHoverBg : _lightBtnHoverBg)
                : (dark ? _darkBtnBg : _lightBtnBg);

        var borderBrush = (active || hovered)
            ? _accentOrange
            : (dark ? _darkBtnBorder : _lightBtnBorder);

        var pen = new Pen(borderBrush, 1.0);
        dc.DrawRoundedRectangle(fill, pen, rect, 3, 3);

        var textBrush = active
            ? (dark ? _darkTitle : _lightTitle)
            : (dark ? _darkLabel : _lightLabel);

        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _uiTypeface, 10.5, textBrush, dpi);
        dc.DrawText(ft, new Point(rect.Left + (rect.Width - ft.Width) * 0.5, rect.Top + (rect.Height - ft.Height) * 0.5));
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        SoundFieldDisplayMode? hit = _polarSamplePillRect.Contains(p)
            ? SoundFieldDisplayMode.PolarSample
            : _polarLevelPillRect.Contains(p)
                ? SoundFieldDisplayMode.PolarLevel
                : _lissajousPillRect.Contains(p)
                    ? SoundFieldDisplayMode.Lissajous
                    : null;

        Cursor = hit.HasValue ? Cursors.Hand : Cursors.Arrow;
        if (_hoveredMode != hit)
        {
            _hoveredMode = hit;
            InvalidateVisual();
        }
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_hoveredMode.HasValue)
        {
            _hoveredMode = null;
            InvalidateVisual();
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_polarSamplePillRect.Contains(p))
        {
            Mode = SoundFieldDisplayMode.PolarSample;
            e.Handled = true;
        }
        else if (_polarLevelPillRect.Contains(p))
        {
            Mode = SoundFieldDisplayMode.PolarLevel;
            e.Handled = true;
        }
        else if (_lissajousPillRect.Contains(p))
        {
            Mode = SoundFieldDisplayMode.Lissajous;
            e.Handled = true;
        }
    }

    private static SolidColorBrush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush FrozenAlphaBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
