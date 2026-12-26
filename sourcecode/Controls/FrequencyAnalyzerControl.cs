using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioWavePlayer.Controls;

/// <summary>
/// Resonic Pro-inspired real-time FFT Frequency Analyzer with smooth steel-blue filled curve,
/// logarithmic &amp; linear frequency modes, temporal ballistics, and hover frequency/note/dB readout.
/// </summary>
public sealed class FrequencyAnalyzerControl : FrameworkElement
{
    private const int FftSize = 4096;
    private const int HalfFft = FftSize / 2;
    private const int DisplayBins = 240;
    private const double MinDb = -86.0;
    private const double MaxDb = -2.0;
    private const double MinLogFreq = 24.0;

    private static readonly float[] HannWindow = BuildHannWindow(FftSize);
    private static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private readonly double[] _fftReal = new double[FftSize];
    private readonly double[] _fftImag = new double[FftSize];
    private readonly double[] _magDb = new double[HalfFft + 1];
    private readonly double[] _smoothed = new double[DisplayBins];
    private readonly double[] _target = new double[DisplayBins];
    private readonly float[] _sampleScratch = new float[FftSize];

    private bool _isHovering;
    private Point _hoverPos;
    private bool _isSelectingBand;
    private double _dragStartX;
    private double _dragAnchorHz;

    private readonly Typeface _typeface = new("Consolas");
    private readonly Typeface _titleTypeface = new("Segoe UI");
    private readonly SolidColorBrush _darkBg = FrozenBrush(26, 29, 36);            // #1A1D24 Resonic dark charcoal
    private readonly SolidColorBrush _lightBg = FrozenBrush(242, 245, 248);
    private readonly SolidColorBrush _darkBorder = FrozenBrush(37, 42, 51);
    private readonly SolidColorBrush _lightBorder = FrozenBrush(203, 211, 223);
    private readonly SolidColorBrush _darkTitle = FrozenBrush(226, 232, 240);
    private readonly SolidColorBrush _lightTitle = FrozenBrush(28, 36, 48);
    private readonly SolidColorBrush _darkGrid = FrozenBrush(40, 45, 54);
    private readonly SolidColorBrush _lightGrid = FrozenBrush(216, 222, 230);
    private readonly SolidColorBrush _darkLabel = FrozenBrush(122, 136, 152);
    private readonly SolidColorBrush _lightLabel = FrozenBrush(96, 108, 122);
    private readonly SolidColorBrush _darkStroke = FrozenBrush(142, 160, 182);     // #8EA0B6 crisp top edge
    private readonly SolidColorBrush _lightStroke = FrozenBrush(72, 92, 116);
    private readonly SolidColorBrush _hoverLine = FrozenAlphaBrush(140, 148, 174, 204);
    private readonly SolidColorBrush _hoverPillBg = FrozenAlphaBrush(215, 22, 26, 33);
    private readonly SolidColorBrush _hoverPillText = FrozenBrush(234, 240, 248);
    private readonly SolidColorBrush _bandDimDark = FrozenAlphaBrush(140, 10, 12, 17);
    private readonly SolidColorBrush _bandDimLight = FrozenAlphaBrush(115, 226, 232, 240);
    private readonly SolidColorBrush _bandFill = FrozenAlphaBrush(44, 208, 224, 120);
    private readonly SolidColorBrush _bandEdge = FrozenBrush(208, 224, 120);
    private readonly SolidColorBrush _bandPillText = FrozenBrush(18, 22, 26);
    private readonly LinearGradientBrush _darkFill;
    private readonly LinearGradientBrush _lightFill;

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsLinearScaleProperty =
        DependencyProperty.Register(nameof(IsLinearScale), typeof(bool), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SampleRateProperty =
        DependencyProperty.Register(nameof(SampleRate), typeof(int), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata(44100, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FormatSubtitleProperty =
        DependencyProperty.Register(nameof(FormatSubtitle), typeof(string), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedLowHzProperty =
        DependencyProperty.Register(nameof(SelectedLowHz), typeof(double), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedHighHzProperty =
        DependencyProperty.Register(nameof(SelectedHighHz), typeof(double), typeof(FrequencyAnalyzerControl),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsDarkTheme
    {
        get => (bool)GetValue(IsDarkThemeProperty);
        set => SetValue(IsDarkThemeProperty, value);
    }

    public bool IsLinearScale
    {
        get => (bool)GetValue(IsLinearScaleProperty);
        set => SetValue(IsLinearScaleProperty, value);
    }

    public int SampleRate
    {
        get => (int)GetValue(SampleRateProperty);
        set => SetValue(SampleRateProperty, Math.Max(8000, value));
    }

    public string FormatSubtitle
    {
        get => (string)GetValue(FormatSubtitleProperty);
        set => SetValue(FormatSubtitleProperty, value);
    }

    public double SelectedLowHz
    {
        get => (double)GetValue(SelectedLowHzProperty);
        set => SetValue(SelectedLowHzProperty, Math.Max(0, value));
    }

    public double SelectedHighHz
    {
        get => (double)GetValue(SelectedHighHzProperty);
        set => SetValue(SelectedHighHzProperty, Math.Max(0, value));
    }

    public bool HasBandSelection => SelectedHighHz > SelectedLowHz + 5.0;

    public event EventHandler<FrequencyBandSelectionEventArgs>? BandSelectionChanged;

    public FrequencyAnalyzerControl()
    {
        SnapsToDevicePixels = true;
        Cursor = Cursors.Cross;

        // Resonic Pro cool steel-slate vertical fill gradient
        _darkFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(228, 134, 152, 174), 0.0),  // #8698AE
                new GradientStop(Color.FromArgb(215, 112, 128, 149), 0.5),  // #708095
                new GradientStop(Color.FromArgb(195, 92, 106, 126), 1.0)    // #5C6A7E
            ]
        };
        _darkFill.Freeze();

        _lightFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(210, 96, 118, 144), 0.0),
                new GradientStop(Color.FromArgb(175, 122, 142, 166), 1.0)
            ]
        };
        _lightFill.Freeze();

        MouseDown += OnAnalyzerMouseDown;
        MouseMove += OnAnalyzerMouseMove;
        MouseUp += OnAnalyzerMouseUp;
        MouseLeave += (_, _) =>
        {
            _isHovering = false;
            InvalidateVisual();
        };
    }

    public void ClearBandSelection()
    {
        SelectedLowHz = 0;
        SelectedHighHz = 0;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _isSelectingBand = false;
        base.OnLostMouseCapture(e);
    }

    private void OnAnalyzerMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Right)
        {
            ClearBandSelection();
            BandSelectionChanged?.Invoke(this, new FrequencyBandSelectionEventArgs(false, 0, 0));
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || ActualWidth <= 0)
        {
            return;
        }

        var pos = e.GetPosition(this);
        CaptureMouse();
        _isSelectingBand = true;
        _dragStartX = pos.X;
        _dragAnchorHz = XToFrequency(pos.X, ActualWidth);
        e.Handled = true;
    }

    private void OnAnalyzerMouseMove(object sender, MouseEventArgs e)
    {
        _isHovering = true;
        _hoverPos = e.GetPosition(this);

        if (_isSelectingBand && e.LeftButton == MouseButtonState.Pressed && ActualWidth > 0)
        {
            if (Math.Abs(_hoverPos.X - _dragStartX) >= 4)
            {
                var currentHz = XToFrequency(_hoverPos.X, ActualWidth);
                var low = Math.Min(_dragAnchorHz, currentHz);
                var high = Math.Max(_dragAnchorHz, currentHz);
                if (high - low >= 10.0)
                {
                    SelectedLowHz = low;
                    SelectedHighHz = high;
                    BandSelectionChanged?.Invoke(this, new FrequencyBandSelectionEventArgs(true, low, high));
                }
            }
        }
        else if (_isSelectingBand && e.LeftButton != MouseButtonState.Pressed)
        {
            _isSelectingBand = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
        }

        InvalidateVisual();
    }

    private void OnAnalyzerMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSelectingBand)
        {
            return;
        }

        _isSelectingBand = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartX) < 4)
        {
            if (HasBandSelection)
            {
                ClearBandSelection();
                BandSelectionChanged?.Invoke(this, new FrequencyBandSelectionEventArgs(false, 0, 0));
            }
        }
        else if (HasBandSelection)
        {
            BandSelectionChanged?.Invoke(this, new FrequencyBandSelectionEventArgs(true, SelectedLowHz, SelectedHighHz));
        }

        e.Handled = true;
    }

    private double XToFrequency(double x, double width)
    {
        var nyquist = Math.Max(4000.0, SampleRate / 2.0);
        var t = Math.Clamp(x / Math.Max(1.0, width), 0.0, 1.0);
        return IsLinearScale
            ? Math.Clamp(t * nyquist, 0.0, nyquist)
            : Math.Clamp(Math.Exp(Math.Log(MinLogFreq) + (Math.Log(nyquist) - Math.Log(MinLogFreq)) * t), MinLogFreq, nyquist);
    }

    private double FrequencyToX(double hz, double width)
    {
        var nyquist = Math.Max(4000.0, SampleRate / 2.0);
        var clamped = Math.Clamp(hz, IsLinearScale ? 0.0 : MinLogFreq, nyquist);
        var norm = IsLinearScale
            ? clamped / nyquist
            : (Math.Log(clamped) - Math.Log(MinLogFreq)) / (Math.Log(nyquist) - Math.Log(MinLogFreq));
        return Math.Clamp(norm * width, 0.0, width);
    }

    public float[] SampleScratchBuffer => _sampleScratch;

    public void UpdateFromSamples(float[] samples, int sampleRate, bool isPlaying)
    {
        if (sampleRate > 0 && SampleRate != sampleRate)
        {
            SampleRate = sampleRate;
        }

        if (!isPlaying || samples.Length < FftSize)
        {
            var anyActive = false;
            for (var i = 0; i < DisplayBins; i++)
            {
                _smoothed[i] *= 0.84;
                if (_smoothed[i] < 0.001) _smoothed[i] = 0;
                else anyActive = true;
            }

            if (anyActive)
            {
                InvalidateVisual();
            }

            return;
        }

        for (var i = 0; i < FftSize; i++)
        {
            _fftReal[i] = samples[i] * HannWindow[i];
            _fftImag[i] = 0;
        }

        ComputeFftInPlace(_fftReal, _fftImag);

        const double norm = 2.0 / FftSize;
        for (var b = 0; b <= HalfFft; b++)
        {
            var re = b == HalfFft ? _fftReal[0] : _fftReal[b];
            var im = b == HalfFft ? 0.0 : _fftImag[b];
            var mag = Math.Sqrt(re * re + im * im) * norm;
            _magDb[b] = mag <= 1e-9 ? -120.0 : 20.0 * Math.Log10(mag);
        }

        var nyquist = SampleRate / 2.0;
        var logMin = Math.Log(MinLogFreq);
        var logMax = Math.Log(nyquist);

        for (var i = 0; i < DisplayBins; i++)
        {
            var t0 = i / (double)DisplayBins;
            var t1 = (i + 1) / (double)DisplayBins;

            double f0, f1;
            if (IsLinearScale)
            {
                f0 = t0 * nyquist;
                f1 = t1 * nyquist;
            }
            else
            {
                f0 = Math.Exp(logMin + (logMax - logMin) * t0);
                f1 = Math.Exp(logMin + (logMax - logMin) * t1);
            }

            var b0 = Math.Clamp((int)Math.Floor(f0 * FftSize / SampleRate), 1, HalfFft);
            var b1 = Math.Clamp((int)Math.Ceiling(f1 * FftSize / SampleRate), b0, HalfFft);

            var peakDb = -120.0;
            if (b0 == b1)
            {
                // Linear interpolation between adjacent FFT bins for silky-smooth bass curves (just like Resonic Pro!)
                var exactBin = Math.Clamp(((f0 + f1) * 0.5) * FftSize / SampleRate, 1.0, HalfFft - 1.0);
                var idx = (int)Math.Floor(exactBin);
                var frac = exactBin - idx;
                peakDb = _magDb[idx] * (1.0 - frac) + _magDb[idx + 1] * frac;
            }
            else
            {
                for (var b = b0; b <= b1; b++)
                {
                    if (_magDb[b] > peakDb) peakDb = _magDb[b];
                }
            }

            // Mild 3 dB/octave pink-noise visual tilt so high frequencies stay balanced
            var centerFreq = Math.Max(MinLogFreq, (f0 + f1) * 0.5);
            var tiltDb = Math.Log2(centerFreq / 250.0) * 1.8;
            var level = Math.Clamp((peakDb + tiltDb - MinDb) / (MaxDb - MinDb), 0.0, 1.0);
            _target[i] = level;
        }

        // Gentle 3-tap spatial smoothing + fast attack / smooth release temporal ballistics
        for (var i = 0; i < DisplayBins; i++)
        {
            var left = _target[Math.Max(0, i - 1)];
            var mid = _target[i];
            var right = _target[Math.Min(DisplayBins - 1, i + 1)];
            var spatial = left * 0.22 + mid * 0.56 + right * 0.22;

            var current = _smoothed[i];
            var alpha = spatial > current ? 0.58 : 0.20;
            _smoothed[i] = current + (spatial - current) * alpha;
        }

        InvalidateVisual();
    }

    public void Reset()
    {
        Array.Clear(_smoothed);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 20 || height < 20)
        {
            return;
        }

        var rect = new Rect(0, 0, width, height);
        dc.DrawRectangle(IsDarkTheme ? _darkBg : _lightBg, new Pen(IsDarkTheme ? _darkBorder : _lightBorder, 1), rect);

        DrawGridAndLabels(dc, rect);
        DrawSpectrumCurve(dc, rect);
        DrawBandSelectionOverlay(dc, rect);
        DrawCenteredTitle(dc, rect);

        if (_isHovering)
        {
            DrawHoverReadout(dc, rect);
        }
    }

    private void DrawCenteredTitle(DrawingContext dc, Rect rect)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var title = IsLinearScale ? "Freq: Lin" : "Freq: Log";
        var ft = new FormattedText(
            title,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            _titleTypeface,
            12.5,
            IsDarkTheme ? _darkTitle : _lightTitle,
            dpi);
        dc.DrawText(ft, new Point((rect.Width - ft.Width) * 0.5, 6));
    }

    private void DrawBandSelectionOverlay(DrawingContext dc, Rect rect)
    {
        if (!HasBandSelection)
        {
            return;
        }

        var x1 = Math.Round(FrequencyToX(SelectedLowHz, rect.Width));
        var x2 = Math.Round(FrequencyToX(SelectedHighHz, rect.Width));
        if (x2 <= x1 + 1)
        {
            return;
        }

        var dimBrush = IsDarkTheme ? _bandDimDark : _bandDimLight;
        if (x1 > 0)
        {
            dc.DrawRectangle(dimBrush, null, new Rect(0, 0, x1, rect.Height));
        }

        if (x2 < rect.Width)
        {
            dc.DrawRectangle(dimBrush, null, new Rect(x2, 0, rect.Width - x2, rect.Height));
        }

        dc.DrawRectangle(_bandFill, null, new Rect(x1, 0, x2 - x1, rect.Height));

        var edgePen = new Pen(_bandEdge, 1.5);
        dc.DrawLine(edgePen, new Point(x1 + 0.5, 0), new Point(x1 + 0.5, rect.Height));
        dc.DrawLine(edgePen, new Point(x2 - 0.5, 0), new Point(x2 - 0.5, rect.Height));

        var label = $"{FormatHzShort(SelectedLowHz)} – {FormatHzShort(SelectedHighHz)}";
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, _bandPillText, dpi);
        var pillW = Math.Ceiling(ft.Width + 12);
        var pillH = Math.Ceiling(ft.Height + 4);
        var pillX = Math.Clamp((x1 + x2 - pillW) / 2.0, 4, Math.Max(4, rect.Width - pillW - 4));
        dc.DrawRoundedRectangle(_bandEdge, null, new Rect(pillX, 28, pillW, pillH), 2, 2);
        dc.DrawText(ft, new Point(pillX + 6, 30));
    }

    private static string FormatHzShort(double hz) =>
        hz >= 1000 ? $"{hz / 1000:0.00} kHz" : $"{hz:0} Hz";

    private void DrawGridAndLabels(DrawingContext dc, Rect rect)
    {
        var gridPen = new Pen(IsDarkTheme ? _darkGrid : _lightGrid, 1);
        var labelBrush = IsDarkTheme ? _darkLabel : _lightLabel;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var nyquist = SampleRate / 2.0;

        const double plotTop = 26.0;
        var plotHeight = Math.Max(20.0, rect.Height - plotTop);

        // Horizontal dB reference lines
        double[] dbLines = [-12, -24, -36, -48, -60, -72];
        foreach (var db in dbLines)
        {
            var norm = Math.Clamp((db - MinDb) / (MaxDb - MinDb), 0, 1);
            var y = Math.Round(plotTop + plotHeight * (1.0 - norm)) + 0.5;
            if (y > plotTop + 14 && y < rect.Height - 16)
            {
                dc.DrawLine(gridPen, new Point(0, y), new Point(rect.Width, y));
                var ft = new FormattedText($"{db:0}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 9.5, labelBrush, dpi);
                dc.DrawText(ft, new Point(6, y - ft.Height - 1));
            }
        }

        // Vertical frequency lines (below the centered title strip)
        double[] freqTicks = IsLinearScale
            ? [2000, 5000, 10000, 15000, 20000, 30000, 40000]
            : [50, 100, 200, 500, 1000, 2000, 5000, 10000, 15000, 20000];

        var logMin = Math.Log(MinLogFreq);
        var logMax = Math.Log(nyquist);

        foreach (var f in freqTicks)
        {
            if (f <= MinLogFreq || f >= nyquist * 0.98)
            {
                continue;
            }

            var normX = IsLinearScale
                ? f / nyquist
                : (Math.Log(f) - logMin) / (logMax - logMin);

            var x = Math.Round(rect.Width * normX) + 0.5;
            if (x > 28 && x < rect.Width - 28)
            {
                dc.DrawLine(gridPen, new Point(x, plotTop), new Point(x, rect.Height));
                var label = f >= 1000 ? $"{f / 1000:0.#}k" : $"{f:0}";
                var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 9.5, labelBrush, dpi);
                dc.DrawText(ft, new Point(x + 3, plotTop + 2));
            }
        }

        // Top-left subtle mode badge
        var modeText = IsLinearScale
            ? $"Frequency Analyzer · Linear (0–{nyquist / 1000:0.#} kHz)  ·  Drag to isolate band, Click/Right-click to clear"
            : $"Frequency Analyzer · Logarithmic (24 Hz–{nyquist / 1000:0.#} kHz)  ·  Drag to isolate band, Click/Right-click to clear";
        if (!string.IsNullOrWhiteSpace(FormatSubtitle))
        {
            modeText = $"{FormatSubtitle}   ·   {modeText}";
        }

        var ftMode = new FormattedText(modeText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 10.5, labelBrush, dpi);
        dc.DrawText(ftMode, new Point(8, rect.Height - ftMode.Height - 5));
    }

    private void DrawSpectrumCurve(DrawingContext dc, Rect rect)
    {
        var width = rect.Width;
        var height = rect.Height;
        var bottomY = height;
        var usableHeight = Math.Max(8, height - 28);

        var fillGeo = new StreamGeometry();
        var strokeGeo = new StreamGeometry();

        using (var fg = fillGeo.Open())
        using (var sg = strokeGeo.Open())
        {
            var firstY = bottomY - _smoothed[0] * usableHeight;
            fg.BeginFigure(new Point(0, bottomY), isFilled: true, isClosed: true);
            fg.LineTo(new Point(0, firstY), isStroked: false, isSmoothJoin: false);
            sg.BeginFigure(new Point(0, firstY), isFilled: false, isClosed: false);

            for (var i = 1; i < DisplayBins; i++)
            {
                var x = width * i / (DisplayBins - 1);
                var y = bottomY - _smoothed[i] * usableHeight;
                var pt = new Point(x, y);
                fg.LineTo(pt, isStroked: false, isSmoothJoin: true);
                sg.LineTo(pt, isStroked: true, isSmoothJoin: true);
            }

            fg.LineTo(new Point(width, bottomY), isStroked: false, isSmoothJoin: false);
        }

        fillGeo.Freeze();
        strokeGeo.Freeze();

        dc.DrawGeometry(IsDarkTheme ? _darkFill : _lightFill, null, fillGeo);
        dc.DrawGeometry(null, new Pen(IsDarkTheme ? _darkStroke : _lightStroke, 1.3), strokeGeo);
    }

    private void DrawHoverReadout(DrawingContext dc, Rect rect)
    {
        var x = Math.Clamp(_hoverPos.X, 0, rect.Width);
        var y = Math.Clamp(_hoverPos.Y, 0, rect.Height);
        var pen = new Pen(_hoverLine, 1);
        dc.DrawLine(pen, new Point(Math.Round(x) + 0.5, 0), new Point(Math.Round(x) + 0.5, rect.Height));

        var nyquist = SampleRate / 2.0;
        var t = Math.Clamp(x / Math.Max(1, rect.Width), 0, 1);
        var freq = IsLinearScale
            ? t * nyquist
            : Math.Exp(Math.Log(MinLogFreq) + (Math.Log(nyquist) - Math.Log(MinLogFreq)) * t);

        var db = MinDb + (1.0 - Math.Clamp(y / Math.Max(1, rect.Height), 0, 1)) * (MaxDb - MinDb);
        var freqStr = freq >= 1000 ? $"{freq / 1000:0.00} kHz" : $"{freq:0} Hz";
        var noteStr = FrequencyToNote(freq);
        var text = string.IsNullOrEmpty(noteStr)
            ? $"{freqStr}  {db:0.0} dB"
            : $"{freqStr} ({noteStr})  {db:0.0} dB";

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 11, _hoverPillText, dpi);
        var pillW = ft.Width + 12;
        var pillH = ft.Height + 6;
        var pillX = Math.Clamp(x + 8, 6, Math.Max(6, rect.Width - pillW - 6));
        var pillY = Math.Clamp(y - pillH - 6, 22, Math.Max(22, rect.Height - pillH - 6));

        dc.DrawRoundedRectangle(_hoverPillBg, null, new Rect(pillX, pillY, pillW, pillH), 3, 3);
        dc.DrawText(ft, new Point(pillX + 6, pillY + 3));
    }

    private static string FrequencyToNote(double freq)
    {
        if (freq < 20 || freq > 18000) return "";
        var midi = (int)Math.Round(69 + 12 * Math.Log2(freq / 440.0));
        if (midi < 0 || midi > 127) return "";
        var name = NoteNames[midi % 12];
        var octave = (midi / 12) - 1;
        return $"{name}{octave}";
    }

    private static void ComputeFftInPlace(double[] real, double[] imag)
    {
        var n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var halfLen = len >> 1;
            var angle = -2.0 * Math.PI / len;
            var wLenRe = Math.Cos(angle);
            var wLenIm = Math.Sin(angle);

            for (var i = 0; i < n; i += len)
            {
                var wRe = 1.0;
                var wIm = 0.0;
                for (var j = 0; j < halfLen; j++)
                {
                    var uRe = real[i + j];
                    var uIm = imag[i + j];
                    var vRe = real[i + j + halfLen] * wRe - imag[i + j + halfLen] * wIm;
                    var vIm = real[i + j + halfLen] * wIm + imag[i + j + halfLen] * wRe;

                    real[i + j] = uRe + vRe;
                    imag[i + j] = uIm + vIm;
                    real[i + j + halfLen] = uRe - vRe;
                    imag[i + j + halfLen] = uIm - vIm;

                    var nextWRe = wRe * wLenRe - wIm * wLenIm;
                    wIm = wRe * wLenIm + wIm * wLenRe;
                    wRe = nextWRe;
                }
            }
        }
    }

    private static float[] BuildHannWindow(int size)
    {
        var window = new float[size];
        for (var i = 0; i < size; i++)
        {
            window[i] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (size - 1))));
        }

        return window;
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

public sealed class FrequencyBandSelectionEventArgs(bool isActive, double lowHz, double highHz) : EventArgs
{
    public bool IsActive { get; } = isActive;
    public double LowHz { get; } = lowHz;
    public double HighHz { get; } = highHz;
}
