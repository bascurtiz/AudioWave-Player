using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace AudioWavePlayer.Controls;

/// <summary>
/// WPF Track subclass that enforces a generous minimum thumb length (e.g. 42 px)
/// so scroll handles remain easy to see and grab even in lists with tens of thousands of tracks.
/// </summary>
public sealed class MinThumbTrack : Track
{
    public static readonly DependencyProperty MinThumbLengthProperty =
        DependencyProperty.Register(nameof(MinThumbLength), typeof(double), typeof(MinThumbTrack),
            new FrameworkPropertyMetadata(42.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    public double MinThumbLength
    {
        get => (double)GetValue(MinThumbLengthProperty);
        set => SetValue(MinThumbLengthProperty, value);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var result = base.ArrangeOverride(arrangeSize);

        var thumb = Thumb;
        if (thumb is null || double.IsNaN(ViewportSize) || ViewportSize <= 0)
        {
            return result;
        }

        var isVertical = Orientation == Orientation.Vertical;
        var trackLength = isVertical ? arrangeSize.Height : arrangeSize.Width;
        var range = Maximum - Minimum;
        if (trackLength <= 1 || range <= 0)
        {
            return result;
        }

        var naturalThumb = trackLength * (ViewportSize / (range + ViewportSize));
        var minTarget = Math.Min(MinThumbLength, trackLength * 0.45);
        if (naturalThumb >= minTarget)
        {
            return result;
        }

        var thumbLength = Math.Max(8.0, minTarget);
        var remaining = Math.Max(0.0, trackLength - thumbLength);
        var fraction = Math.Clamp((Value - Minimum) / range, 0.0, 1.0);

        if (isVertical)
        {
            var topLen = IsDirectionReversed ? remaining * fraction : remaining * (1.0 - fraction);
            var bottomLen = Math.Max(0.0, remaining - topLen);
            var firstBtn = IsDirectionReversed ? DecreaseRepeatButton : IncreaseRepeatButton;
            var secondBtn = IsDirectionReversed ? IncreaseRepeatButton : DecreaseRepeatButton;

            firstBtn?.Arrange(new Rect(0, 0, arrangeSize.Width, topLen));
            thumb.Arrange(new Rect(0, topLen, arrangeSize.Width, thumbLength));
            secondBtn?.Arrange(new Rect(0, topLen + thumbLength, arrangeSize.Width, bottomLen));
        }
        else
        {
            var leftLen = IsDirectionReversed ? remaining * (1.0 - fraction) : remaining * fraction;
            var rightLen = Math.Max(0.0, remaining - leftLen);
            var firstBtn = IsDirectionReversed ? IncreaseRepeatButton : DecreaseRepeatButton;
            var secondBtn = IsDirectionReversed ? DecreaseRepeatButton : IncreaseRepeatButton;

            firstBtn?.Arrange(new Rect(0, 0, leftLen, arrangeSize.Height));
            thumb.Arrange(new Rect(leftLen, 0, thumbLength, arrangeSize.Height));
            secondBtn?.Arrange(new Rect(leftLen + thumbLength, 0, rightLen, arrangeSize.Height));
        }

        return result;
    }
}
