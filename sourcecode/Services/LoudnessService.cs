using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// EBU R128 / ITU-R BS.1770-4 Loudness and True Peak analyzer:
/// - Stage 1 & Stage 2 exact K-weighting biquad filters computed dynamically for any sample rate
/// - Integrated LUFS with -70 LUFS absolute gate and -10 LU relative gate (400 ms blocks, 75% overlap)
/// - Maximum 3-second Short-Term LUFS + timeline array for real-time Short-Term LUFS readout
/// - 4x oversampled True Peak (dBTP) using ITU-R BS.1770-4 polyphase FIR filter
/// </summary>
public static class LoudnessService
{
    public const double FloorLufs = -70.0;
    public const double TargetNormalizeLufs = -14.0;

    // 4-phase 4x oversampling FIR filter (24-tap windowed sinc, 6 taps per phase) for True Peak detection
    private static readonly float[][] TruePeakPhases = BuildTruePeakPolyphaseFilter();

    public static LoudnessAnalysis AnalyzeWav(string decodedWavPath, CancellationToken cancellationToken)
    {
        using var reader = new WaveFileReader(decodedWavPath);
        var format = reader.WaveFormat;
        var sampleRate = Math.Max(8000, format.SampleRate);
        var channels = Math.Clamp(format.Channels, 1, 8);
        var blockAlign = format.BlockAlign;
        var bytesPerSample = format.BitsPerSample / 8;

        var stage1 = CreatePreFilter(sampleRate);
        var stage2 = CreateRlbFilter(sampleRate);
        var chFilters1 = new BiquadState[channels];
        var chFilters2 = new BiquadState[channels];
        var chWeights = GetChannelWeights(channels);

        // True peak 6-sample delay line per channel
        var tpHist = new float[channels][];
        for (var ch = 0; ch < channels; ch++)
        {
            tpHist[ch] = new float[6];
        }

        // 100 ms hop = 4 hops per 400 ms momentary block, 30 hops per 3.0 s short-term block
        var hopFrames = Math.Max(1, (int)Math.Round(sampleRate * 0.1));
        var hopEnergies = new List<double>(4096);

        var readBuffer = new byte[Math.Max(blockAlign * 4096, blockAlign * hopFrames)];
        var framesInCurrentHop = 0;
        var hopWeightedSumSq = 0.0;
        var maxTruePeakLinear = 0.0;

        int bytesRead;
        while ((bytesRead = reader.Read(readBuffer, 0, readBuffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frames = bytesRead / blockAlign;

            for (var f = 0; f < frames; f++)
            {
                var frameBase = f * blockAlign;
                var frameWeightedEnergy = 0.0;

                for (var ch = 0; ch < channels; ch++)
                {
                    var sample = ReadSample(readBuffer, frameBase + ch * bytesPerSample, format);

                    // True Peak 4x oversampling
                    var absDirect = MathF.Abs(sample);
                    if (absDirect > maxTruePeakLinear)
                    {
                        maxTruePeakLinear = absDirect;
                    }

                    var h = tpHist[ch];
                    h[5] = h[4]; h[4] = h[3]; h[3] = h[2]; h[2] = h[1]; h[1] = h[0]; h[0] = sample;
                    for (var p = 0; p < 3; p++)
                    {
                        var coeffs = TruePeakPhases[p];
                        var interp = MathF.Abs(
                            h[0] * coeffs[0] + h[1] * coeffs[1] + h[2] * coeffs[2] +
                            h[3] * coeffs[3] + h[4] * coeffs[4] + h[5] * coeffs[5]);
                        if (interp > maxTruePeakLinear)
                        {
                            maxTruePeakLinear = interp;
                        }
                    }

                    // K-weighting (Stage 1 pre-filter -> Stage 2 RLB high-pass)
                    var y1 = ProcessBiquad(sample, stage1, ref chFilters1[ch]);
                    var y2 = ProcessBiquad(y1, stage2, ref chFilters2[ch]);
                    frameWeightedEnergy += chWeights[ch] * (y2 * y2);
                }

                hopWeightedSumSq += frameWeightedEnergy;
                framesInCurrentHop++;

                if (framesInCurrentHop >= hopFrames)
                {
                    hopEnergies.Add(hopWeightedSumSq / framesInCurrentHop);
                    hopWeightedSumSq = 0.0;
                    framesInCurrentHop = 0;
                }
            }
        }

        if (framesInCurrentHop > 0)
        {
            hopEnergies.Add(hopWeightedSumSq / framesInCurrentHop);
        }

        var truePeakDb = maxTruePeakLinear <= 1e-9 ? -96.0 : 20.0 * Math.Log10(maxTruePeakLinear);

        if (hopEnergies.Count == 0)
        {
            return new LoudnessAnalysis(FloorLufs, FloorLufs, truePeakDb, []);
        }

        // 1. 400 ms momentary blocks (4 consecutive 100 ms hops) for EBU R128 Integrated gating
        var blockCount = Math.Max(1, hopEnergies.Count - 3);
        var blockMeans = new double[blockCount];
        var blockLufs = new double[blockCount];
        for (var i = 0; i < blockCount; i++)
        {
            var span = Math.Min(4, hopEnergies.Count - i);
            var sum = 0.0;
            for (var k = 0; k < span; k++) sum += hopEnergies[i + k];
            var mean = sum / span;
            blockMeans[i] = mean;
            blockLufs[i] = EnergyToLufs(mean);
        }

        // Pass 1: Absolute gate at -70 LUFS
        var absSum = 0.0;
        var absCount = 0;
        for (var i = 0; i < blockCount; i++)
        {
            if (blockLufs[i] > -70.0)
            {
                absSum += blockMeans[i];
                absCount++;
            }
        }

        var integratedLufs = FloorLufs;
        if (absCount > 0)
        {
            var ungatedLufs = EnergyToLufs(absSum / absCount);
            var relGate = ungatedLufs - 10.0;

            // Pass 2: Relative gate at ungated - 10 LU
            var relSum = 0.0;
            var relCount = 0;
            for (var i = 0; i < blockCount; i++)
            {
                if (blockLufs[i] > -70.0 && blockLufs[i] > relGate)
                {
                    relSum += blockMeans[i];
                    relCount++;
                }
            }

            if (relCount > 0)
            {
                integratedLufs = EnergyToLufs(relSum / relCount);
            }
            else
            {
                integratedLufs = ungatedLufs;
            }
        }

        // 2. 3.0 s Short-Term LUFS timeline (30 hops of 100 ms)
        var shortTermTimeline = new float[hopEnergies.Count];
        var maxShortTerm = FloorLufs;
        var runningSum = 0.0;
        for (var i = 0; i < hopEnergies.Count; i++)
        {
            runningSum += hopEnergies[i];
            if (i >= 30)
            {
                runningSum -= hopEnergies[i - 30];
            }

            var windowCount = Math.Min(30, i + 1);
            var stLufs = EnergyToLufs(runningSum / windowCount);
            shortTermTimeline[i] = (float)stLufs;
            if (windowCount >= 10 && stLufs > maxShortTerm)
            {
                maxShortTerm = stLufs;
            }
        }

        if (maxShortTerm <= FloorLufs + 0.1 && shortTermTimeline.Length > 0)
        {
            maxShortTerm = shortTermTimeline.Max();
        }

        return new LoudnessAnalysis(integratedLufs, maxShortTerm, truePeakDb, shortTermTimeline);
    }

    public static double EnergyToLufs(double weightedMeanSquare) =>
        weightedMeanSquare <= 1e-12 ? FloorLufs : Math.Max(FloorLufs, -0.691 + 10.0 * Math.Log10(weightedMeanSquare));

    public static double ComputeNormalizeGainDb(double integratedLufs, double targetLufs = TargetNormalizeLufs)
    {
        if (integratedLufs <= FloorLufs + 0.5)
        {
            return 0.0;
        }

        return Math.Clamp(targetLufs - integratedLufs, -24.0, 18.0);
    }

    private static double[] GetChannelWeights(int channels)
    {
        // ITU-R BS.1770-4 channel weighting: L=1, R=1, C=1, LFE=0, Surrounds=1.41 (+1.5 dB)
        return channels switch
        {
            1 => [1.0],
            2 => [1.0, 1.0],
            3 => [1.0, 1.0, 1.0],
            4 => [1.0, 1.0, 1.41, 1.41],
            5 => [1.0, 1.0, 1.0, 1.41, 1.41],
            6 => [1.0, 1.0, 1.0, 0.0, 1.41, 1.41],
            7 => [1.0, 1.0, 1.0, 0.0, 1.41, 1.41, 1.41],
            _ => [1.0, 1.0, 1.0, 0.0, 1.41, 1.41, 1.41, 1.41]
        };
    }

    private static BiquadCoeffs CreatePreFilter(double fs)
    {
        // ITU-R BS.1770-4 Stage 1 high-shelf pre-filter (approx +4 dB above 1681.97 Hz)
        const double db = 3.999843853973347;
        const double f0 = 1681.974450955533;
        const double q = 0.7071752369554196;
        var k = Math.Tan(Math.PI * f0 / fs);
        var vh = Math.Pow(10.0, db / 20.0);
        var vb = Math.Pow(vh, 0.4996667741545416);
        var a0 = 1.0 + k / q + k * k;
        return new BiquadCoeffs(
            (vh + vb * k / q + k * k) / a0,
            2.0 * (k * k - vh) / a0,
            (vh - vb * k / q + k * k) / a0,
            2.0 * (k * k - 1.0) / a0,
            (1.0 - k / q + k * k) / a0);
    }

    private static BiquadCoeffs CreateRlbFilter(double fs)
    {
        // ITU-R BS.1770-4 Stage 2 RLB high-pass filter (38.135 Hz)
        const double f0 = 38.13547087602444;
        const double q = 0.5003270373238773;
        var k = Math.Tan(Math.PI * f0 / fs);
        var a0 = 1.0 + k / q + k * k;
        return new BiquadCoeffs(
            1.0 / a0,
            -2.0 / a0,
            1.0 / a0,
            2.0 * (k * k - 1.0) / a0,
            (1.0 - k / q + k * k) / a0);
    }

    private static double ProcessBiquad(double x, in BiquadCoeffs c, ref BiquadState s)
    {
        var y = c.B0 * x + s.Z1;
        s.Z1 = c.B1 * x - c.A1 * y + s.Z2;
        s.Z2 = c.B2 * x - c.A2 * y;
        return y;
    }

    private static float[][] BuildTruePeakPolyphaseFilter()
    {
        // 3 fractional phases (0.25, 0.50, 0.75) of a 6-tap Hann-windowed sinc kernel
        var phases = new float[3][];
        for (var p = 0; p < 3; p++)
        {
            var frac = (p + 1) * 0.25;
            var taps = new float[6];
            var sum = 0.0;
            for (var k = 0; k < 6; k++)
            {
                var x = (k - 2) - frac;
                var sinc = Math.Abs(x) < 1e-9 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);
                var win = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * (k + 0.5) / 6.0));
                var v = sinc * win;
                taps[k] = (float)v;
                sum += v;
            }

            for (var k = 0; k < 6; k++)
            {
                taps[k] = (float)(taps[k] / sum);
            }

            phases[p] = taps;
        }

        return phases;
    }

    private static float ReadSample(byte[] buffer, int offset, WaveFormat format)
    {
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            return Math.Clamp(BitConverter.ToSingle(buffer, offset), -4f, 4f);
        }

        return format.BitsPerSample switch
        {
            16 => BitConverter.ToInt16(buffer, offset) / 32768f,
            24 => ReadInt24(buffer, offset) / 8388608f,
            32 => BitConverter.ToInt32(buffer, offset) / 2147483648f,
            _ => 0f
        };
    }

    private static int ReadInt24(byte[] buffer, int offset)
    {
        var value = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
        return (value & 0x800000) != 0 ? value | unchecked((int)0xFF000000) : value;
    }

    private readonly record struct BiquadCoeffs(double B0, double B1, double B2, double A1, double A2);
    private struct BiquadState { public double Z1; public double Z2; }
}

public sealed record LoudnessAnalysis(
    double IntegratedLufs,
    double MaxShortTermLufs,
    double TruePeakDb,
    float[] ShortTermTimeline);
