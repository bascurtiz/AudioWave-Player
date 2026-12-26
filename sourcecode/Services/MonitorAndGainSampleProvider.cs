using NAudio.Wave;

namespace AudioWavePlayer.Services;

public enum MonitorMode
{
    Stereo,
    Mono,
    Mid,
    Side,
    LeftOnly,
    RightOnly,
    SwapLR
}

/// <summary>
/// Real-time WaveBuffer-safe studio monitor, loudness-normalization gain, and multichannel channel-routing DSP:
/// - Monitoring modes: Stereo, Mono, Mid, Side, Left, Right, Swap L/R
/// - Dim (-12 dB) instant attenuation
/// - Auto-Normalize / Loudness-Matched Gain (-14 LUFS) with transparent soft safety limiter
/// - Multichannel (>2 ch, up to 8 ch / 7.1) per-channel Mute/Solo selection + automatic stereo downmix when needed
/// - Lock-free per-channel live Peak & RMS metering snapshot for the multichannel LevelMeterControl
/// </summary>
public sealed class MonitorAndGainSampleProvider : ISampleProvider
{
    private const float InvSqrt2 = 0.70710678f;
    private const float DimLinearGain = 0.25118864f; // -12 dB

    private readonly ISampleProvider _source;
    private readonly int _sourceChannels;
    private readonly int _outputChannels;
    private readonly float[] _livePeak = new float[8];
    private readonly float[] _liveRms = new float[8];
    private readonly bool[] _channelMuted = new bool[8];
    private readonly bool[] _channelSolo = new bool[8];
    private float[] _sourceScratch = [];

    private volatile int _monitorMode = (int)MonitorMode.Stereo;
    private volatile bool _dimEnabled;
    private volatile float _autoGainLinear = 1.0f;
    private volatile bool _autoGainEnabled;
    private volatile float _userVolume = 0.80f;

    public MonitorAndGainSampleProvider(ISampleProvider source, int outputChannels)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _sourceChannels = Math.Clamp(source.WaveFormat.Channels, 1, 8);
        _outputChannels = Math.Clamp(outputChannels, 1, 8);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, _outputChannels);
    }

    public WaveFormat WaveFormat { get; }
    public int SourceChannels => _sourceChannels;
    public int OutputChannels => _outputChannels;

    public MonitorMode Mode
    {
        get => (MonitorMode)_monitorMode;
        set => _monitorMode = (int)value;
    }

    public bool DimEnabled
    {
        get => _dimEnabled;
        set => _dimEnabled = value;
    }

    public bool AutoNormalizeEnabled
    {
        get => _autoGainEnabled;
        set => _autoGainEnabled = value;
    }

    public float UserVolume
    {
        get => _userVolume;
        set => _userVolume = Math.Clamp(value, 0f, 1f);
    }

    public void SetAutoGainDb(double gainDb)
    {
        var clamped = Math.Clamp(gainDb, -24.0, 18.0);
        _autoGainLinear = (float)Math.Pow(10.0, clamped / 20.0);
    }

    public void SetChannelMask(ReadOnlySpan<bool> muted, ReadOnlySpan<bool> solo)
    {
        for (var i = 0; i < 8; i++)
        {
            _channelMuted[i] = i < muted.Length && muted[i];
            _channelSolo[i] = i < solo.Length && solo[i];
        }
    }

    public void CopyLiveChannelLevels(float[] rmsOut, float[] peakOut)
    {
        var n = Math.Min(_sourceChannels, Math.Min(rmsOut.Length, peakOut.Length));
        for (var ch = 0; ch < n; ch++)
        {
            rmsOut[ch] = Volatile.Read(ref _liveRms[ch]);
            peakOut[ch] = Volatile.Read(ref _livePeak[ch]);
        }
    }

    public void ResetMeters()
    {
        for (var ch = 0; ch < 8; ch++)
        {
            Volatile.Write(ref _liveRms[ch], 0f);
            Volatile.Write(ref _livePeak[ch], 0f);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        var framesRequested = count / _outputChannels;
        if (framesRequested <= 0)
        {
            return 0;
        }

        var neededSourceSamples = framesRequested * _sourceChannels;
        if (_sourceScratch.Length < neededSourceSamples)
        {
            _sourceScratch = new float[neededSourceSamples];
        }

        var sourceSamplesRead = _source.Read(_sourceScratch, 0, neededSourceSamples);
        var framesRead = sourceSamplesRead / _sourceChannels;
        if (framesRead <= 0)
        {
            return 0;
        }

        var mode = (MonitorMode)_monitorMode;
        var totalGain = _userVolume * (_dimEnabled ? DimLinearGain : 1.0f) * (_autoGainEnabled ? _autoGainLinear : 1.0f);

        // Snapshot channel solo/mute state for this block
        var anySolo = false;
        for (var ch = 0; ch < _sourceChannels; ch++)
        {
            if (_channelSolo[ch])
            {
                anySolo = true;
                break;
            }
        }

        Span<float> chSumSq = stackalloc float[8];
        Span<float> chPeak = stackalloc float[8];
        Span<float> frame = stackalloc float[8];

        for (var f = 0; f < framesRead; f++)
        {
            var srcBase = f * _sourceChannels;
            for (var ch = 0; ch < _sourceChannels; ch++)
            {
                var raw = _sourceScratch[srcBase + ch];
                if (!float.IsFinite(raw)) raw = 0f;

                var active = anySolo ? _channelSolo[ch] : !_channelMuted[ch];
                var s = active ? raw : 0f;
                frame[ch] = s;

                // Measure live per-channel Peak & RMS (including auto-normalize gain, excluding monitor dim/user volume)
                var meterSample = _autoGainEnabled ? SoftLimit(s * _autoGainLinear) : s;
                var abs = MathF.Abs(meterSample);
                if (abs > chPeak[ch]) chPeak[ch] = abs;
                chSumSq[ch] += meterSample * meterSample;
            }

            var dstBase = offset + f * _outputChannels;

            if (_sourceChannels <= 2 && _outputChannels == 2)
            {
                var l = frame[0];
                var r = _sourceChannels >= 2 ? frame[1] : frame[0];
                ApplyStereoMonitorMode(mode, ref l, ref r);
                buffer[dstBase] = SoftLimit(l * totalGain);
                buffer[dstBase + 1] = SoftLimit(r * totalGain);
            }
            else if (_outputChannels == 2 && _sourceChannels > 2)
            {
                // ITU-R 5.1 / 7.1 -> Stereo downmix respecting per-channel mute/solo mask
                var fl = frame[0];
                var fr = frame[1];
                var fc = _sourceChannels > 2 ? frame[2] : 0f;
                var lfe = _sourceChannels > 3 ? frame[3] : 0f;
                var bl = _sourceChannels > 4 ? frame[4] : 0f;
                var br = _sourceChannels > 5 ? frame[5] : 0f;
                var sl = _sourceChannels > 6 ? frame[6] : 0f;
                var sr = _sourceChannels > 7 ? frame[7] : 0f;

                var l = fl + fc * InvSqrt2 + lfe * 0.5f + bl * InvSqrt2 + sl * InvSqrt2;
                var r = fr + fc * InvSqrt2 + lfe * 0.5f + br * InvSqrt2 + sr * InvSqrt2;
                // Gentle headroom scaling when multiple surround channels sum
                var norm = _sourceChannels >= 6 ? 0.65f : 0.78f;
                l *= norm;
                r *= norm;

                ApplyStereoMonitorMode(mode, ref l, ref r);
                buffer[dstBase] = SoftLimit(l * totalGain);
                buffer[dstBase + 1] = SoftLimit(r * totalGain);
            }
            else if (_outputChannels == 1)
            {
                var sum = 0f;
                for (var ch = 0; ch < _sourceChannels; ch++) sum += frame[ch];
                buffer[dstBase] = SoftLimit((sum / _sourceChannels) * totalGain);
            }
            else
            {
                // Native multichannel pass-through (3..8 channels)
                var l = frame[0];
                var r = _sourceChannels > 1 ? frame[1] : frame[0];
                ApplyStereoMonitorMode(mode, ref l, ref r);
                buffer[dstBase] = SoftLimit(l * totalGain);
                buffer[dstBase + 1] = SoftLimit(r * totalGain);
                for (var ch = 2; ch < _outputChannels; ch++)
                {
                    var s = ch < _sourceChannels ? frame[ch] : 0f;
                    buffer[dstBase + ch] = SoftLimit(s * totalGain);
                }
            }
        }

        var invFrames = 1.0f / framesRead;
        for (var ch = 0; ch < _sourceChannels; ch++)
        {
            Volatile.Write(ref _livePeak[ch], chPeak[ch]);
            Volatile.Write(ref _liveRms[ch], MathF.Sqrt(chSumSq[ch] * invFrames));
        }

        return framesRead * _outputChannels;
    }

    private static void ApplyStereoMonitorMode(MonitorMode mode, ref float l, ref float r)
    {
        switch (mode)
        {
            case MonitorMode.Mono:
                var mono = (l + r) * 0.5f;
                l = mono;
                r = mono;
                break;
            case MonitorMode.Mid:
                var mid = (l + r) * InvSqrt2;
                l = mid;
                r = mid;
                break;
            case MonitorMode.Side:
                var side = (l - r) * InvSqrt2;
                l = side;
                r = side;
                break;
            case MonitorMode.LeftOnly:
                r = l;
                break;
            case MonitorMode.RightOnly:
                l = r;
                break;
            case MonitorMode.SwapLR:
                (l, r) = (r, l);
                break;
        }
    }

    private static float SoftLimit(float x)
    {
        if (x > 0.96f)
        {
            return 0.96f + 0.04f * MathF.Tanh((x - 0.96f) / 0.04f);
        }

        if (x < -0.96f)
        {
            return -0.96f + 0.04f * MathF.Tanh((x + 0.96f) / 0.04f);
        }

        return x;
    }
}
