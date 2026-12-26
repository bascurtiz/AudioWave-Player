using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioWavePlayer.Controls;

/// <summary>
/// Resonic Pro-inspired stereo & multichannel (up to 8ch / 7.1) Peak / RMS / Peak-Hold level meter
/// with clickable per-channel Mute (left-click) & Solo (right-click / Shift+click) controls and live LUFS footer.
/// </summary>
public sealed class LevelMeterControl : FrameworkElement
{
    private const double FloorDb = -60.0;
    private static readonly string[] MultichannelLabels = ["FL", "FR", "C", "LFE", "BL", "BR", "SL", "SR"];

    private readonly Typeface _typeface = new("Consolas");

    // Resonic Pro dark level meter palette
    private readonly SolidColorBrush _darkTrackBg = FrozenBrush(18, 20, 24);         // #121418
    private readonly SolidColorBrush _darkHeaderBg = FrozenBrush(22, 25, 30);        // #16191E
    private readonly SolidColorBrush _darkDivider = FrozenBrush(34, 38, 46);         // #22262E
    private readonly SolidColorBrush _darkPeakBar = FrozenBrush(52, 66, 82);         // #344252
    private readonly SolidColorBrush _darkPeakEdge = FrozenBrush(78, 100, 124);      // #4E647C
    private readonly SolidColorBrush _darkPeakHold = FrozenBrush(124, 157, 196);     // #7C9DC4
    private readonly SolidColorBrush _darkReadout = FrozenBrush(155, 180, 210);      // #9BB4D2
    private readonly SolidColorBrush _darkTick = FrozenBrush(92, 104, 118);

    // Light theme counterparts
    private readonly SolidColorBrush _lightTrackBg = FrozenBrush(230, 234, 240);
    private readonly SolidColorBrush _lightHeaderBg = FrozenBrush(220, 226, 234);
    private readonly SolidColorBrush _lightDivider = FrozenBrush(196, 204, 214);
    private readonly SolidColorBrush _lightPeakBar = FrozenBrush(142, 162, 184);
    private readonly SolidColorBrush _lightPeakEdge = FrozenBrush(106, 130, 156);
    private readonly SolidColorBrush _lightPeakHold = FrozenBrush(52, 88, 130);
    private readonly SolidColorBrush _lightReadout = FrozenBrush(36, 48, 64);
    private readonly SolidColorBrush _lightTick = FrozenBrush(118, 130, 144);

    private readonly SolidColorBrush _clipActive = FrozenBrush(229, 72, 77);         // #E5484D
    private readonly SolidColorBrush _soloAccent = FrozenBrush(255, 122, 61);        // #FF7A3D
    private readonly SolidColorBrush _mutedOverlay = FrozenAlphaBrush(145, 14, 16, 20);
    private readonly LinearGradientBrush _rmsGradient;

    private int _channelCount = 2;
    private readonly double[] _chRmsDb = [FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb];
    private readonly double[] _chPeakDb = [FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb];
    private readonly double[] _chPeakHoldDb = [FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb, FloorDb];
    private readonly bool[] _chClipped = new bool[8];
    private readonly bool[] _chMuted = new bool[8];
    private readonly bool[] _chSolo = new bool[8];
    private readonly Rect[] _channelHitRects = new Rect[8];
    private double _headerHitBottom = 19;

    public static readonly DependencyProperty LeftRmsDbProperty =
        DependencyProperty.Register(nameof(LeftRmsDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RightRmsDbProperty =
        DependencyProperty.Register(nameof(RightRmsDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LeftPeakDbProperty =
        DependencyProperty.Register(nameof(LeftPeakDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RightPeakDbProperty =
        DependencyProperty.Register(nameof(RightPeakDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LeftPeakHoldDbProperty =
        DependencyProperty.Register(nameof(LeftPeakHoldDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RightPeakHoldDbProperty =
        DependencyProperty.Register(nameof(RightPeakHoldDb), typeof(double), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(FloorDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LeftClippedProperty =
        DependencyProperty.Register(nameof(LeftClipped), typeof(bool), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RightClippedProperty =
        DependencyProperty.Register(nameof(RightClipped), typeof(bool), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkThemeProperty =
        DependencyProperty.Register(nameof(IsDarkTheme), typeof(bool), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LufsReadoutTextProperty =
        DependencyProperty.Register(nameof(LufsReadoutText), typeof(string), typeof(LevelMeterControl),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public double LeftRmsDb { get => (double)GetValue(LeftRmsDbProperty); set => SetValue(LeftRmsDbProperty, value); }
    public double RightRmsDb { get => (double)GetValue(RightRmsDbProperty); set => SetValue(RightRmsDbProperty, value); }
    public double LeftPeakDb { get => (double)GetValue(LeftPeakDbProperty); set => SetValue(LeftPeakDbProperty, value); }
    public double RightPeakDb { get => (double)GetValue(RightPeakDbProperty); set => SetValue(RightPeakDbProperty, value); }
    public double LeftPeakHoldDb { get => (double)GetValue(LeftPeakHoldDbProperty); set => SetValue(LeftPeakHoldDbProperty, value); }
    public double RightPeakHoldDb { get => (double)GetValue(RightPeakHoldDbProperty); set => SetValue(RightPeakHoldDbProperty, value); }
    public bool LeftClipped { get => (bool)GetValue(LeftClippedProperty); set => SetValue(LeftClippedProperty, value); }
    public bool RightClipped { get => (bool)GetValue(RightClippedProperty); set => SetValue(RightClippedProperty, value); }
    public bool IsDarkTheme { get => (bool)GetValue(IsDarkThemeProperty); set => SetValue(IsDarkThemeProperty, value); }
    public string LufsReadoutText { get => (string)GetValue(LufsReadoutTextProperty); set => SetValue(LufsReadoutTextProperty, value); }

    public int ChannelCount => _channelCount;
    public ReadOnlySpan<bool> ChannelMuted => _chMuted;
    public ReadOnlySpan<bool> ChannelSolo => _chSolo;

    public event EventHandler? ResetRequested;
    public event EventHandler? ChannelMaskChanged;

    public LevelMeterControl()
    {
        Cursor = Cursors.Hand;
        ToolTip = "Peak / RMS / Peak-Hold meter · Click top to reset · Multichannel: Click channel to Mute, Right-click/Shift+Click to Solo";
        SnapsToDevicePixels = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

        _rmsGradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            [
                new GradientStop(Color.FromRgb(88, 206, 102), 0.00),
                new GradientStop(Color.FromRgb(78, 178, 102), 0.24),
                new GradientStop(Color.FromRgb(70, 126, 108), 0.50),
                new GradientStop(Color.FromRgb(64, 88, 99), 0.78),
                new GradientStop(Color.FromRgb(56, 73, 86), 1.00)
            ]
        };
        _rmsGradient.Freeze();
    }

    public void SetChannelCount(int channels)
    {
        var clamped = Math.Clamp(channels, 1, 8);
        if (_channelCount != clamped)
        {
            _channelCount = clamped;
            Array.Clear(_chMuted);
            Array.Clear(_chSolo);
            InvalidateVisual();
        }
    }

    public void ClearChannelMask()
    {
        Array.Clear(_chMuted);
        Array.Clear(_chSolo);
        ChannelMaskChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void UpdateMultichannelLevels(
        int channels,
        ReadOnlySpan<double> rmsDb,
        ReadOnlySpan<double> peakDb,
        ReadOnlySpan<double> peakHoldDb,
        ReadOnlySpan<bool> clipped)
    {
        _channelCount = Math.Clamp(channels, 1, 8);
        for (var i = 0; i < _channelCount; i++)
        {
            _chRmsDb[i] = i < rmsDb.Length ? rmsDb[i] : FloorDb;
            _chPeakDb[i] = i < peakDb.Length ? peakDb[i] : FloorDb;
            _chPeakHoldDb[i] = i < peakHoldDb.Length ? peakHoldDb[i] : FloorDb;
            _chClipped[i] = i < clipped.Length && clipped[i];
        }

        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (_channelCount > 2 && pos.Y > _headerHitBottom)
        {
            for (var ch = 0; ch < _channelCount; ch++)
            {
                if (_channelHitRects[ch].Contains(pos))
                {
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                    {
                        _chSolo[ch] = !_chSolo[ch];
                    }
                    else
                    {
                        _chMuted[ch] = !_chMuted[ch];
                    }

                    ChannelMaskChanged?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }
        }

        ResetRequested?.Invoke(this, EventArgs.Empty);
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (_channelCount > 2)
        {
            for (var ch = 0; ch < _channelCount; ch++)
            {
                if (_channelHitRects[ch].Contains(pos))
                {
                    _chSolo[ch] = !_chSolo[ch];
                    ChannelMaskChanged?.Invoke(this, EventArgs.Empty);
                    InvalidateVisual();
                    e.Handled = true;
                    return;
                }
            }

            ClearChannelMask();
            e.Handled = true;
            return;
        }

        base.OnMouseRightButtonDown(e);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 32 || height < 56)
        {
            return;
        }

        var hasLufs = !string.IsNullOrWhiteSpace(LufsReadoutText);
        const double headerHeight = 18;
        const double labelFooterHeight = 14;
        var lufsFooterHeight = hasLufs ? 14.0 : 0.0;
        _headerHitBottom = headerHeight + 1;

        var meterTop = headerHeight + 1;
        var meterHeight = Math.Max(20, height - meterTop - labelFooterHeight - lufsFooterHeight);

        if (_channelCount <= 2)
        {
            // Symmetrical stereo layout: [ L ]  dB scale  [ R ], centered over Analyzer button below
            const double centerScaleWidth = 20;
            var barWidth = Math.Max(14, Math.Floor((width - centerScaleWidth) / 2.0));
            var leftX = 0d;
            var scaleCenterX = width * 0.5;
            var rightX = Math.Max(barWidth + 10, width - barWidth);

            _channelHitRects[0] = new Rect(leftX, 0, barWidth, height - lufsFooterHeight);
            _channelHitRects[1] = new Rect(rightX, 0, barWidth, height - lufsFooterHeight);

            DrawChannel(dc, leftX, headerHeight, meterTop, barWidth, meterHeight, LeftRmsDb, LeftPeakDb, LeftPeakHoldDb, LeftClipped, "L", false, false, compact: false);
            DrawChannel(dc, rightX, headerHeight, meterTop, barWidth, meterHeight, RightRmsDb, RightPeakDb, RightPeakHoldDb, RightClipped, "R", false, false, compact: false);
            DrawScale(dc, scaleCenterX, meterTop, meterHeight, centered: true);
        }
        else
        {
            // Multichannel layout (3..8 ch, e.g. 5.1 / 7.1): [FL][FR][C][LFE][BL][BR]... + right dB scale
            const double rightScaleWidth = 18;
            const double gap = 2;
            var availW = Math.Max(48, width - rightScaleWidth);
            var barWidth = Math.Max(14, Math.Floor((availW - gap * (_channelCount - 1)) / _channelCount));
            var anySolo = false;
            for (var i = 0; i < _channelCount; i++)
            {
                if (_chSolo[i]) { anySolo = true; break; }
            }

            var x = 0d;
            for (var ch = 0; ch < _channelCount; ch++)
            {
                var label = ch < MultichannelLabels.Length ? MultichannelLabels[ch] : $"{ch + 1}";
                var isDimmed = anySolo ? !_chSolo[ch] : _chMuted[ch];
                _channelHitRects[ch] = new Rect(x, 0, barWidth, height - lufsFooterHeight);
                DrawChannel(
                    dc, x, headerHeight, meterTop, barWidth, meterHeight,
                    _chRmsDb[ch], _chPeakDb[ch], _chPeakHoldDb[ch], _chClipped[ch],
                    label, isDimmed, _chSolo[ch], compact: barWidth < 26);
                x += barWidth + gap;
            }

            DrawScale(dc, Math.Min(width - 14, x + 2), meterTop, meterHeight, centered: false);
        }

        if (hasLufs)
        {
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ftLufs = new FormattedText(
                LufsReadoutText,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                _typeface,
                8.5,
                IsDarkTheme ? _darkReadout : _lightReadout,
                dpi);
            var lx = Math.Max(0, (width - ftLufs.Width) * 0.5);
            var ly = height - lufsFooterHeight + 1;
            dc.DrawText(ftLufs, new Point(lx, ly));
        }
    }

    private void DrawChannel(
        DrawingContext dc,
        double x,
        double headerHeight,
        double top,
        double width,
        double height,
        double rmsDb,
        double peakDb,
        double peakHoldDb,
        bool clipped,
        string label,
        bool isMutedOrDimmed,
        bool isSoloed,
        bool compact)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Top numeric peak-hold header cell
        var headerBg = clipped ? _clipActive : (IsDarkTheme ? _darkHeaderBg : _lightHeaderBg);
        dc.DrawRectangle(headerBg, null, new Rect(x, 0, width, headerHeight));

        var readoutText = peakHoldDb <= FloorDb + 0.1
            ? "-∞"
            : peakHoldDb >= -0.05
                ? (compact ? "0" : "0.0")
                : (compact ? $"{peakHoldDb:0}" : $"{peakHoldDb:0.0}");
        var readoutBrush = clipped ? Brushes.White : (IsDarkTheme ? _darkReadout : _lightReadout);
        var ftReadout = new FormattedText(readoutText, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, compact ? 8.0 : 9.5, readoutBrush, dpi);
        dc.DrawText(ftReadout, new Point(x + Math.Max(0.5, (width - ftReadout.Width) / 2), Math.Max(1, (headerHeight - ftReadout.Height) / 2)));

        dc.DrawRectangle(IsDarkTheme ? _darkDivider : _lightDivider, null, new Rect(x, headerHeight, width, 1));

        // Meter background
        var meterRect = new Rect(x, top, width, height);
        dc.DrawRectangle(IsDarkTheme ? _darkTrackBg : _lightTrackBg, null, meterRect);

        // Peak bar
        var peakNorm = DbToNorm(peakDb);
        if (peakNorm > 0.002)
        {
            var peakH = Math.Round(height * peakNorm);
            var peakY = top + height - peakH;
            dc.DrawRectangle(IsDarkTheme ? _darkPeakBar : _lightPeakBar, null, new Rect(x, peakY, width, peakH));
            dc.DrawRectangle(IsDarkTheme ? _darkPeakEdge : _lightPeakEdge, null, new Rect(x, peakY, width, 1));
        }

        // Centered inner RMS bar
        var rmsNorm = DbToNorm(rmsDb);
        if (rmsNorm > 0.002)
        {
            var rmsH = Math.Round(height * rmsNorm);
            var rmsY = top + height - rmsH;
            var inset = Math.Max(2, Math.Round(width * 0.22));
            var rmsW = Math.Max(3, width - inset * 2);

            dc.PushClip(new RectangleGeometry(new Rect(x + inset, rmsY, rmsW, rmsH)));
            dc.DrawRectangle(_rmsGradient, null, new Rect(x + inset, top, rmsW, height));
            dc.Pop();
        }

        // Peak Hold cap line
        var holdNorm = DbToNorm(peakHoldDb);
        if (holdNorm > 0.005)
        {
            var holdY = Math.Clamp(Math.Round(top + height - height * holdNorm), top, top + height - 2);
            var holdBrush = (clipped || peakHoldDb >= -0.1) ? _clipActive : (IsDarkTheme ? _darkPeakHold : _lightPeakHold);
            dc.DrawRectangle(holdBrush, null, new Rect(x, holdY, width, 1.5));
        }

        if (isMutedOrDimmed)
        {
            dc.DrawRectangle(_mutedOverlay, null, meterRect);
        }

        if (isSoloed)
        {
            dc.DrawRectangle(null, new Pen(_soloAccent, 1.25), new Rect(x + 0.5, top + 0.5, width - 1, height - 1));
        }

        // Channel label at bottom
        var labelBrush = isSoloed
            ? _soloAccent
            : isMutedOrDimmed
                ? _clipActive
                : (IsDarkTheme ? _darkTick : _lightTick);
        var ftCh = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, compact ? 8.0 : 9.0, labelBrush, dpi);
        dc.DrawText(ftCh, new Point(x + Math.Max(0, (width - ftCh.Width) / 2), top + height + 2));
    }

    private void DrawScale(DrawingContext dc, double xOrCenter, double top, double height, bool centered)
    {
        double[] marks = [0, -6, -12, -24, -36, -48];
        var tickBrush = IsDarkTheme ? _darkTick : _lightTick;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var db in marks)
        {
            var norm = DbToNorm(db);
            var y = Math.Round(top + height - height * norm);
            var text = db == 0 ? "0" : $"{Math.Abs(db):0}";
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 8.5, tickBrush, dpi);
            var tx = centered ? Math.Round(xOrCenter - ft.Width * 0.5) : xOrCenter;
            dc.DrawText(ft, new Point(tx, Math.Clamp(y - ft.Height / 2, top, top + height - ft.Height)));
        }
    }

    private static double DbToNorm(double db) => Math.Clamp((db - FloorDb) / Math.Abs(FloorDb), 0, 1);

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
