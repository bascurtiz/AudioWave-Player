using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Studio-grade real-time tempo-locked pitch shifter powered by Rubber Band Library v3 (R3 Finer engine)
/// with Formant Preservation, High-Consistency live pitch shifting, and Stereo Phase Coherence.
/// Includes zero-overhead bypass at 1.0x / disabled and WaveBuffer-safe direct element output.
/// </summary>
public sealed class TempoLockPitchSampleProvider : ISampleProvider, IDisposable
{
    private const int ProcessChunkFrames = 512;

    // RubberBandOptions bitflags from rubberband/RubberBandStretcher.h (v3)
    private const int OptionProcessRealTime = 0x00000001;
    private const int OptionFormantShifted = 0x00000000;
    private const int OptionFormantPreserved = 0x01000000;
    private const int OptionPitchHighConsistency = 0x04000000;
    private const int OptionChannelsTogether = 0x10000000;
    private const int OptionEngineFiner = 0x20000000; // R3 multi-resolution engine

    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly object _sync = new();

    private IntPtr _state;
    private double _pitchScale = 1.0;
    private bool _enabled;
    private bool _preserveFormants;
    private bool _disposed;
    private bool _sentFinal;
    private int _discardRemaining;

    private float[] _interleavedIn = [];
    private float[][]? _inCh;
    private float[][]? _outCh;
    private GCHandle[]? _inHandles;
    private GCHandle[]? _outHandles;
    private IntPtr[]? _inPtrs;
    private IntPtr[]? _outPtrs;
    private float[][]? _zeroCh;
    private GCHandle[]? _zeroHandles;
    private IntPtr[]? _zeroPtrs;

    public TempoLockPitchSampleProvider(ISampleProvider source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);
        _sampleRate = Math.Max(8000, WaveFormat.SampleRate);
    }

    public WaveFormat WaveFormat { get; }

    public void Configure(bool enabled, double pitchFactor, bool preserveFormants = false)
    {
        var clamped = Math.Clamp(pitchFactor, 0.5, 2.0);
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            var wasActive = _enabled && Math.Abs(_pitchScale - 1.0) >= 0.0005;
            var formantChanged = _preserveFormants != preserveFormants;
            _enabled = enabled;
            _pitchScale = clamped;
            _preserveFormants = preserveFormants;
            var isActive = _enabled && Math.Abs(_pitchScale - 1.0) >= 0.0005;

            if (isActive)
            {
                if (_state == IntPtr.Zero)
                {
                    CreateEngineLocked(clamped);
                }
                else
                {
                    rubberband_set_pitch_scale(_state, clamped);
                    if (formantChanged)
                    {
                        rubberband_set_formant_option(_state, _preserveFormants ? OptionFormantPreserved : OptionFormantShifted);
                    }

                    if (!wasActive)
                    {
                        ResetEngineLocked();
                    }
                }
            }
            else if (wasActive && _state != IntPtr.Zero)
            {
                ResetEngineLocked();
            }
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            if (_disposed || _state == IntPtr.Zero)
            {
                return;
            }

            ResetEngineLocked();
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        lock (_sync)
        {
            if (_disposed || !_enabled || Math.Abs(_pitchScale - 1.0) < 0.0005 || _state == IntPtr.Zero)
            {
                return _source.Read(buffer, offset, count);
            }

            var framesRequested = count / _channels;
            if (framesRequested <= 0)
            {
                return 0;
            }

            var framesWritten = 0;
            var guardIterations = 0;
            const int maxGuardIterations = 256;

            while (framesWritten < framesRequested && guardIterations++ < maxGuardIterations)
            {
                var avail = rubberband_available(_state);
                if (avail < 0)
                {
                    break;
                }

                if (avail > 0)
                {
                    if (_discardRemaining > 0)
                    {
                        var toDiscard = Math.Min(Math.Min(avail, _discardRemaining), ProcessChunkFrames);
                        var discarded = (int)rubberband_retrieve(_state, _outPtrs!, (uint)toDiscard);
                        _discardRemaining = Math.Max(0, _discardRemaining - discarded);
                        continue;
                    }

                    var toRetrieve = Math.Min(Math.Min(avail, framesRequested - framesWritten), ProcessChunkFrames);
                    var retrieved = (int)rubberband_retrieve(_state, _outPtrs!, (uint)toRetrieve);
                    if (retrieved <= 0)
                    {
                        break;
                    }

                    // Interleave directly into NAudio output buffer (WaveBuffer-safe element writes)
                    var outBase = offset + framesWritten * _channels;
                    if (_channels == 2)
                    {
                        var ch0 = _outCh![0];
                        var ch1 = _outCh![1];
                        for (var f = 0; f < retrieved; f++)
                        {
                            var s0 = ch0[f];
                            var s1 = ch1[f];
                            buffer[outBase + f * 2] = float.IsFinite(s0) ? Math.Clamp(s0, -1.0f, 1.0f) : 0f;
                            buffer[outBase + f * 2 + 1] = float.IsFinite(s1) ? Math.Clamp(s1, -1.0f, 1.0f) : 0f;
                        }
                    }
                    else
                    {
                        for (var f = 0; f < retrieved; f++)
                        {
                            var dst = outBase + f * _channels;
                            for (var ch = 0; ch < _channels; ch++)
                            {
                                var s = _outCh![ch][f];
                                buffer[dst + ch] = float.IsFinite(s) ? Math.Clamp(s, -1.0f, 1.0f) : 0f;
                            }
                        }
                    }

                    framesWritten += retrieved;
                    continue;
                }

                // Need more input frames for Rubber Band to produce output
                if (_sentFinal)
                {
                    break;
                }

                var reqFrames = (int)rubberband_get_samples_required(_state);
                var feedFrames = Math.Clamp(reqFrames > 0 ? reqFrames : ProcessChunkFrames, 64, ProcessChunkFrames);
                var samplesToRead = feedFrames * _channels;
                var samplesRead = _source.Read(_interleavedIn, 0, samplesToRead);
                var framesRead = samplesRead / _channels;

                if (framesRead <= 0)
                {
                    _sentFinal = true;
                    rubberband_process(_state, _zeroPtrs!, 0, 1);
                    continue;
                }

                if (_channels == 2)
                {
                    var ch0 = _inCh![0];
                    var ch1 = _inCh![1];
                    for (var f = 0; f < framesRead; f++)
                    {
                        ch0[f] = _interleavedIn[f * 2];
                        ch1[f] = _interleavedIn[f * 2 + 1];
                    }
                }
                else
                {
                    for (var f = 0; f < framesRead; f++)
                    {
                        var src = f * _channels;
                        for (var ch = 0; ch < _channels; ch++)
                        {
                            _inCh![ch][f] = _interleavedIn[src + ch];
                        }
                    }
                }

                rubberband_process(_state, _inPtrs!, (uint)framesRead, 0);
            }

            return framesWritten * _channels;
        }
    }

    private void CreateEngineLocked(double initialPitchScale)
    {
        EnsureBuffersLocked();

        var options =
            OptionProcessRealTime |
            OptionEngineFiner |
            (_preserveFormants ? OptionFormantPreserved : OptionFormantShifted) |
            OptionPitchHighConsistency |
            OptionChannelsTogether;

        _state = rubberband_new((uint)_sampleRate, (uint)_channels, options, 1.0, initialPitchScale);
        if (_state == IntPtr.Zero)
        {
            throw new InvalidOperationException("Failed to initialize Rubber Band R3 engine.");
        }

        rubberband_set_max_process_size(_state, ProcessChunkFrames);
        PrimeEngineStartPadLocked();
    }

    private void ResetEngineLocked()
    {
        if (_state == IntPtr.Zero)
        {
            return;
        }

        rubberband_reset(_state);
        rubberband_set_time_ratio(_state, 1.0);
        rubberband_set_pitch_scale(_state, _pitchScale);
        PrimeEngineStartPadLocked();
    }

    private void PrimeEngineStartPadLocked()
    {
        _sentFinal = false;
        var pad = (int)rubberband_get_preferred_start_pad(_state);
        while (pad > 0)
        {
            var chunk = Math.Min(pad, ProcessChunkFrames);
            rubberband_process(_state, _zeroPtrs!, (uint)chunk, 0);
            pad -= chunk;
        }

        _discardRemaining = (int)rubberband_get_start_delay(_state);
    }

    private void EnsureBuffersLocked()
    {
        if (_inCh is not null)
        {
            return;
        }

        _interleavedIn = new float[ProcessChunkFrames * _channels];
        _inCh = new float[_channels][];
        _outCh = new float[_channels][];
        _zeroCh = new float[_channels][];
        _inHandles = new GCHandle[_channels];
        _outHandles = new GCHandle[_channels];
        _zeroHandles = new GCHandle[_channels];
        _inPtrs = new IntPtr[_channels];
        _outPtrs = new IntPtr[_channels];
        _zeroPtrs = new IntPtr[_channels];

        for (var ch = 0; ch < _channels; ch++)
        {
            _inCh[ch] = new float[ProcessChunkFrames];
            _outCh[ch] = new float[ProcessChunkFrames];
            _zeroCh[ch] = new float[ProcessChunkFrames];

            _inHandles[ch] = GCHandle.Alloc(_inCh[ch], GCHandleType.Pinned);
            _outHandles[ch] = GCHandle.Alloc(_outCh[ch], GCHandleType.Pinned);
            _zeroHandles[ch] = GCHandle.Alloc(_zeroCh[ch], GCHandleType.Pinned);

            _inPtrs[ch] = _inHandles[ch].AddrOfPinnedObject();
            _outPtrs[ch] = _outHandles[ch].AddrOfPinnedObject();
            _zeroPtrs[ch] = _zeroHandles[ch].AddrOfPinnedObject();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_state != IntPtr.Zero)
            {
                rubberband_delete(_state);
                _state = IntPtr.Zero;
            }

            FreeHandles(_inHandles);
            FreeHandles(_outHandles);
            FreeHandles(_zeroHandles);
            _inHandles = null;
            _outHandles = null;
            _zeroHandles = null;
        }

        GC.SuppressFinalize(this);
    }

    ~TempoLockPitchSampleProvider() => Dispose();

    private static void FreeHandles(GCHandle[]? handles)
    {
        if (handles is null)
        {
            return;
        }

        for (var i = 0; i < handles.Length; i++)
        {
            if (handles[i].IsAllocated)
            {
                handles[i].Free();
            }
        }
    }

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr rubberband_new(uint sampleRate, uint channels, int options, double initialTimeRatio, double initialPitchScale);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_delete(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_reset(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_set_time_ratio(IntPtr state, double ratio);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_set_pitch_scale(IntPtr state, double scale);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_set_formant_option(IntPtr state, int options);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint rubberband_get_preferred_start_pad(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint rubberband_get_start_delay(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint rubberband_get_samples_required(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_set_max_process_size(IntPtr state, uint samples);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern void rubberband_process(IntPtr state, [In] IntPtr[] input, uint samples, int final);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern int rubberband_available(IntPtr state);

    [DllImport("librubberband", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint rubberband_retrieve(IntPtr state, [In] IntPtr[] output, uint samples);
}
