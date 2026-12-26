using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Zero-latency, zero-allocation 8th-order (48 dB/octave) Butterworth cascaded biquad band-pass
/// filter for isolating and auditioning a selected frequency range in real time, with optional
/// make-up boost and soft safety limiting.
/// </summary>
public sealed class BandIsolationSampleProvider : ISampleProvider
{
    // Exact 8th-order Butterworth cascaded 2nd-order section Q values (maximally flat passband, 48 dB/oct rolloff)
    private static readonly double[] Butterworth8Q = [0.50979558, 0.60134489, 0.89997622, 2.56291545];
    private const int Stages = 4;

    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly object _sync = new();

    private readonly BiquadFilter[,] _hpFilters; // [channel, stage]
    private readonly BiquadFilter[,] _lpFilters; // [channel, stage]

    private bool _enabled;
    private double _lowHz = 20.0;
    private double _highHz = 20000.0;
    private float _linearGain = 1.0f;

    public BandIsolationSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);
        _sampleRate = Math.Max(8000, WaveFormat.SampleRate);
        _hpFilters = new BiquadFilter[_channels, Stages];
        _lpFilters = new BiquadFilter[_channels, Stages];
    }

    public WaveFormat WaveFormat { get; }

    public void SetBand(bool enabled, double lowHz, double highHz, double boostDb = 0.0)
    {
        var nyquist = _sampleRate * 0.5;
        var clampedLow = Math.Clamp(Math.Min(lowHz, highHz), 0.0, nyquist * 0.96);
        var clampedHigh = Math.Clamp(Math.Max(lowHz, highHz), Math.Min(nyquist, clampedLow + 15.0), nyquist);
        var clampedBoost = Math.Clamp(boostDb, 0.0, 42.0);
        var linearGain = (float)Math.Pow(10.0, clampedBoost / 20.0);

        lock (_sync)
        {
            var wasEnabled = _enabled;
            var freqChanged = Math.Abs(clampedLow - _lowHz) > 0.5 || Math.Abs(clampedHigh - _highHz) > 0.5;

            _enabled = enabled;
            _lowHz = clampedLow;
            _highHz = clampedHigh;
            _linearGain = linearGain;

            if (enabled && (!wasEnabled || freqChanged))
            {
                var safeHpFreq = Math.Clamp(clampedLow, 20.0, nyquist * 0.96);
                var safeLpFreq = Math.Clamp(clampedHigh, 40.0, nyquist * 0.96);
                for (var s = 0; s < Stages; s++)
                {
                    var q = Butterworth8Q[s];
                    var hp = BiquadCoeffs.CreateHighPass(_sampleRate, safeHpFreq, q);
                    var lp = BiquadCoeffs.CreateLowPass(_sampleRate, safeLpFreq, q);

                    for (var ch = 0; ch < _channels; ch++)
                    {
                        _hpFilters[ch, s].SetCoeffs(hp, resetState: !wasEnabled);
                        _lpFilters[ch, s].SetCoeffs(lp, resetState: !wasEnabled);
                    }
                }
            }
            else if (!enabled && wasEnabled)
            {
                ResetFilterStatesUnsafe();
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            ResetFilterStatesUnsafe();
        }
    }

    private void ResetFilterStatesUnsafe()
    {
        for (var ch = 0; ch < _channels; ch++)
        {
            for (var s = 0; s < Stages; s++)
            {
                _hpFilters[ch, s].Reset();
                _lpFilters[ch, s].Reset();
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var read = _source.Read(buffer, offset, count);
        if (read <= 0)
        {
            return read;
        }

        lock (_sync)
        {
            if (!_enabled)
            {
                return read;
            }

            var gain = _linearGain;
            var applyLowPass = _highHz < _sampleRate * 0.48;
            var applyHighPass = _lowHz > 22.0;
            var frames = read / _channels;

            // Direct indexing (100% safe with NAudio's WaveBuffer.FloatBuffer union!)
            for (var f = 0; f < frames; f++)
            {
                var baseIdx = offset + f * _channels;
                for (var ch = 0; ch < _channels; ch++)
                {
                    double x = buffer[baseIdx + ch];

                    if (applyHighPass)
                    {
                        for (var s = 0; s < Stages; s++)
                        {
                            x = _hpFilters[ch, s].Process(x);
                        }
                    }

                    if (applyLowPass)
                    {
                        for (var s = 0; s < Stages; s++)
                        {
                            x = _lpFilters[ch, s].Process(x);
                        }
                    }

                    x *= gain;

                    // Soft safety limiter so high make-up boost (+24/+36 dB) never clips harshly
                    if (x > 0.85 || x < -0.85)
                    {
                        x = 0.96 * Math.Tanh(x / 0.96);
                    }

                    buffer[baseIdx + ch] = double.IsFinite(x) ? (float)x : 0f;
                }
            }
        }

        return read;
    }

    private readonly record struct BiquadCoeffs(double B0, double B1, double B2, double A1, double A2)
    {
        public static BiquadCoeffs CreateHighPass(int sampleRate, double cutoffHz, double q)
        {
            var w0 = 2.0 * Math.PI * cutoffHz / sampleRate;
            var cosW0 = Math.Cos(w0);
            var sinW0 = Math.Sin(w0);
            var alpha = sinW0 / (2.0 * q);

            var b0 = (1.0 + cosW0) * 0.5;
            var b1 = -(1.0 + cosW0);
            var b2 = (1.0 + cosW0) * 0.5;
            var a0 = 1.0 + alpha;
            var a1 = -2.0 * cosW0;
            var a2 = 1.0 - alpha;

            var invA0 = 1.0 / a0;
            return new BiquadCoeffs(b0 * invA0, b1 * invA0, b2 * invA0, a1 * invA0, a2 * invA0);
        }

        public static BiquadCoeffs CreateLowPass(int sampleRate, double cutoffHz, double q)
        {
            var w0 = 2.0 * Math.PI * cutoffHz / sampleRate;
            var cosW0 = Math.Cos(w0);
            var sinW0 = Math.Sin(w0);
            var alpha = sinW0 / (2.0 * q);

            var b0 = (1.0 - cosW0) * 0.5;
            var b1 = 1.0 - cosW0;
            var b2 = (1.0 - cosW0) * 0.5;
            var a0 = 1.0 + alpha;
            var a1 = -2.0 * cosW0;
            var a2 = 1.0 - alpha;

            var invA0 = 1.0 / a0;
            return new BiquadCoeffs(b0 * invA0, b1 * invA0, b2 * invA0, a1 * invA0, a2 * invA0);
        }
    }

    // Direct Form II Transposed biquad (superior numerical stability at high & low frequencies)
    private struct BiquadFilter
    {
        private double _b0, _b1, _b2, _a1, _a2;
        private double _z1, _z2;

        public void SetCoeffs(BiquadCoeffs c, bool resetState)
        {
            _b0 = c.B0;
            _b1 = c.B1;
            _b2 = c.B2;
            _a1 = c.A1;
            _a2 = c.A2;
            if (resetState)
            {
                _z1 = 0;
                _z2 = 0;
            }
        }

        public void Reset()
        {
            _z1 = 0;
            _z2 = 0;
        }

        public double Process(double x)
        {
            var y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;

            // Flush denormals
            if (Math.Abs(_z1) < 1e-24) _z1 = 0;
            if (Math.Abs(_z2) < 1e-24) _z2 = 0;
            return y;
        }
    }
}
