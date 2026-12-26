using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Real-time varispeed (coupled pitch + speed) resampler using linear interpolation.
/// Changing PlaybackRate takes effect immediately without re-decoding the source file.
/// </summary>
public sealed class VarispeedSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly object _sync = new();
    private double _playbackRate = 1.0;
    private float[] _sourceBuffer;
    private int _availableFrames;
    private double _frameCursor;
    private bool _sourceEnded;

    public VarispeedSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _channels = source.WaveFormat.Channels;
        WaveFormat = source.WaveFormat;
        _sourceBuffer = new float[4096 * _channels];
    }

    public WaveFormat WaveFormat { get; }

    public double PlaybackRate
    {
        get
        {
            lock (_sync)
            {
                return _playbackRate;
            }
        }
        set
        {
            var clamped = Math.Clamp(value, 0.25, 4.0);
            lock (_sync)
            {
                _playbackRate = clamped;
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _availableFrames = 0;
            _frameCursor = 0;
            _sourceEnded = false;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var requestedFrames = count / _channels;
        if (requestedFrames <= 0)
        {
            return 0;
        }

        double rate;
        lock (_sync)
        {
            rate = _playbackRate;

            // Fast bypass at 1.0x when no buffered fractional frames remain.
            if (Math.Abs(rate - 1.0) < 0.0001 && _availableFrames == 0)
            {
                return _source.Read(buffer, offset, requestedFrames * _channels);
            }

            var outputFrames = 0;
            while (outputFrames < requestedFrames)
            {
                var baseFrame = (int)Math.Floor(_frameCursor);
                var neededFrames = baseFrame + 2;

                if (neededFrames > _availableFrames && !_sourceEnded)
                {
                    RefillBuffer(baseFrame);
                    baseFrame = (int)Math.Floor(_frameCursor);
                    neededFrames = baseFrame + 2;
                }

                if (baseFrame >= _availableFrames)
                {
                    break;
                }

                var nextFrame = Math.Min(baseFrame + 1, _availableFrames - 1);
                var frac = (float)(_frameCursor - baseFrame);
                var outIndex = offset + outputFrames * _channels;
                var idx0 = baseFrame * _channels;
                var idx1 = nextFrame * _channels;

                for (var ch = 0; ch < _channels; ch++)
                {
                    var s0 = _sourceBuffer[idx0 + ch];
                    var s1 = _sourceBuffer[idx1 + ch];
                    buffer[outIndex + ch] = s0 + (s1 - s0) * frac;
                }

                outputFrames++;
                _frameCursor += rate;
            }

            // Compact consumed frames so _frameCursor stays small.
            var consumed = (int)Math.Floor(_frameCursor);
            if (consumed > 0)
            {
                var remaining = Math.Max(0, _availableFrames - consumed);
                if (remaining > 0)
                {
                    Array.Copy(_sourceBuffer, consumed * _channels, _sourceBuffer, 0, remaining * _channels);
                }

                _availableFrames = remaining;
                _frameCursor -= consumed;
            }

            return outputFrames * _channels;
        }
    }

    private void RefillBuffer(int consumeFrames)
    {
        if (consumeFrames > 0)
        {
            var remaining = Math.Max(0, _availableFrames - consumeFrames);
            if (remaining > 0)
            {
                Array.Copy(_sourceBuffer, consumeFrames * _channels, _sourceBuffer, 0, remaining * _channels);
            }

            _availableFrames = remaining;
            _frameCursor -= consumeFrames;
        }

        var capacityFrames = _sourceBuffer.Length / _channels;
        var minNeeded = (int)Math.Ceiling(_frameCursor) + 2048;
        if (capacityFrames < minNeeded)
        {
            var newCapacityFrames = Math.Max(minNeeded, capacityFrames * 2);
            Array.Resize(ref _sourceBuffer, newCapacityFrames * _channels);
            capacityFrames = newCapacityFrames;
        }

        var freeFrames = capacityFrames - _availableFrames;
        if (freeFrames <= 0)
        {
            return;
        }

        var samplesRead = _source.Read(_sourceBuffer, _availableFrames * _channels, freeFrames * _channels);
        if (samplesRead <= 0)
        {
            _sourceEnded = true;
            return;
        }

        _availableFrames += samplesRead / _channels;
    }
}
