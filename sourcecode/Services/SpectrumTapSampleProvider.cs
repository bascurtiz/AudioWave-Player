using System.Threading;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Lock-free, zero-allocation stereo audio tap that captures the latest post-pitch/varispeed
/// Left and Right samples for both the real-time Frequency Analyzer (mono sum) and the
/// Sound Field vectorscope / phase correlation meter (true stereo L/R).
/// </summary>
public sealed class SpectrumTapSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly float[] _ringL;
    private readonly float[] _ringR;
    private readonly int _mask;
    private int _writeIndex;

    public SpectrumTapSampleProvider(ISampleProvider source, int capacityPowerOfTwo = 8192)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);
        _ringL = new float[capacityPowerOfTwo];
        _ringR = new float[capacityPowerOfTwo];
        _mask = capacityPowerOfTwo - 1;
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var read = _source.Read(buffer, offset, count);
        if (read <= 0)
        {
            return read;
        }

        // Direct indexing (safe with NAudio's WaveBuffer.FloatBuffer union!)
        var frames = read / _channels;
        var w = _writeIndex;

        if (_channels == 1)
        {
            for (var f = 0; f < frames; f++)
            {
                var s = buffer[offset + f];
                var idx = w & _mask;
                _ringL[idx] = s;
                _ringR[idx] = s;
                w++;
            }
        }
        else
        {
            for (var f = 0; f < frames; f++)
            {
                var baseIdx = offset + f * _channels;
                var idx = w & _mask;
                _ringL[idx] = buffer[baseIdx];
                _ringR[idx] = buffer[baseIdx + 1];
                w++;
            }
        }

        Volatile.Write(ref _writeIndex, w);
        return read;
    }

    public void CopyLatestSamples(float[] monoDestination)
    {
        var n = monoDestination.Length;
        var end = Volatile.Read(ref _writeIndex);
        var start = end - n;
        for (var i = 0; i < n; i++)
        {
            var idx = (start + i) & _mask;
            monoDestination[i] = (_ringL[idx] + _ringR[idx]) * 0.5f;
        }
    }

    public void CopyLatestStereoSamples(float[] leftDestination, float[] rightDestination)
    {
        var n = Math.Min(leftDestination.Length, rightDestination.Length);
        var end = Volatile.Read(ref _writeIndex);
        var start = end - n;
        for (var i = 0; i < n; i++)
        {
            var idx = (start + i) & _mask;
            leftDestination[i] = _ringL[idx];
            rightDestination[i] = _ringR[idx];
        }
    }

    public void Clear()
    {
        Array.Clear(_ringL);
        Array.Clear(_ringR);
    }
}
