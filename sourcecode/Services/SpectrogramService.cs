using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Pure C# Radix-2 FFT spectrogram renderer with iZotope RX11-style warm amber/gold/white thermal palette
/// supporting both Linear (0 Hz -> Nyquist, Spek-style for lossless cutoff inspection) and Logarithmic frequency axes.
/// </summary>
public static class SpectrogramService
{
    private const int FftSize = 2048;
    private const int HalfFft = FftSize / 2;
    private const int MaxTimeColumns = 1400;
    private const int ChannelFreqRows = 256;
    private const int ChannelDividerPx = 2;
    private const double MinDb = -96.0;
    private const double MaxDb = -6.0;

    private static readonly float[] HannWindow = BuildHannWindow(FftSize);
    private static readonly uint[] RxThermalLut = BuildRxThermalLut();

    public static SpectrogramData BuildSpectrogram(string decodedWavPath, bool linearScale, CancellationToken cancellationToken)
    {
        var region = BuildSpectrogramRegion(decodedWavPath, linearScale, 0.0, 1.0, MaxTimeColumns, cancellationToken);
        return new SpectrogramData(region.Bitmap, region.SampleRate, region.ChannelCount, region.IsLinearScale);
    }

    /// <summary>
    /// Renders a high-resolution STFT spectrogram slice for the normalized time interval [viewStart .. viewEnd].
    /// When zoomed in, reads only the visible audio window (with single-buffer fast path for short windows)
    /// so every horizontal screen pixel gets crisp, overlapping FFT columns instead of stretched overview pixels.
    /// </summary>
    public static SpectrogramRegionData BuildSpectrogramRegion(
        string decodedWavPath,
        bool linearScale,
        double viewStart,
        double viewEnd,
        int maxColumns,
        CancellationToken cancellationToken)
    {
        viewStart = Math.Clamp(viewStart, 0.0, 0.9999);
        viewEnd = Math.Clamp(viewEnd, viewStart + 0.0001, 1.0);

        using var reader = new WaveFileReader(decodedWavPath);
        var format = reader.WaveFormat;
        var sourceChannels = Math.Max(1, format.Channels);
        var displayChannels = sourceChannels >= 2 ? 2 : 1;
        var sampleRate = Math.Max(8000, format.SampleRate);
        var bytesPerSample = format.BitsPerSample / 8;
        var blockAlign = format.BlockAlign;
        var totalFrames = reader.Length / blockAlign;

        if (totalFrames < FftSize)
        {
            return new SpectrogramRegionData(null, sampleRate, displayChannels, linearScale, viewStart, viewEnd);
        }

        var regionStartFrame = (long)Math.Floor(viewStart * totalFrames);
        var regionEndFrame = (long)Math.Ceiling(viewEnd * totalFrames);
        var regionFrames = Math.Max(1L, regionEndFrame - regionStartFrame);

        var targetMaxColumns = Math.Clamp(maxColumns, 256, MaxTimeColumns);
        // Allow overlapping STFT hops down to 8 frames so deeply zoomed views remain smooth and crisp
        var columns = (int)Math.Clamp(regionFrames / 8, 128, targetMaxColumns);

        var bitmapHeight = displayChannels * ChannelFreqRows + (displayChannels - 1) * ChannelDividerPx;
        var pixels = new uint[columns * bitmapHeight];
        var binMap = linearScale
            ? BuildLinearFrequencyBinMap(ChannelFreqRows)
            : BuildLogFrequencyBinMap(ChannelFreqRows, sampleRate);

        // Fast path: if the required slice (+ FFT half-window padding) fits under 24 MB, read it into RAM once.
        var readStartFrame = Math.Max(0L, regionStartFrame - HalfFft);
        var readEndFrame = Math.Min(totalFrames, regionEndFrame + HalfFft);
        var readFrameCount = Math.Max(0L, readEndFrame - readStartFrame);
        var readByteCount = readFrameCount * blockAlign;
        byte[]? cachedRegionBytes = null;
        if (readByteCount > 0 && readByteCount <= 24 * 1024 * 1024)
        {
            cachedRegionBytes = new byte[readByteCount];
            reader.Position = readStartFrame * blockAlign;
            var offset = 0;
            while (offset < cachedRegionBytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var n = reader.Read(cachedRegionBytes, offset, cachedRegionBytes.Length - offset);
                if (n <= 0) break;
                offset += n;
            }
        }

        var frameBytes = cachedRegionBytes is null ? new byte[FftSize * blockAlign] : null;
        var real = new double[FftSize];
        var imag = new double[FftSize];
        var magDb = new double[HalfFft + 1];

        var viewSpan = viewEnd - viewStart;

        for (var col = 0; col < columns; col++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var colProgress = viewStart + ((col + 0.5) / columns) * viewSpan;
            var centerFrame = (long)Math.Round(colProgress * totalFrames);
            var windowStartFrame = centerFrame - HalfFft;

            byte[] sourceBytes;
            int sourceBaseFrameOffset;
            int availableFrames;

            if (cachedRegionBytes is not null)
            {
                sourceBytes = cachedRegionBytes;
                sourceBaseFrameOffset = (int)(windowStartFrame - readStartFrame);
                availableFrames = (int)readFrameCount;
            }
            else
            {
                var clampedStart = Math.Clamp(windowStartFrame, 0L, Math.Max(0L, totalFrames - FftSize));
                reader.Position = clampedStart * blockAlign;
                var read = reader.Read(frameBytes!, 0, frameBytes!.Length);
                sourceBytes = frameBytes!;
                sourceBaseFrameOffset = 0;
                availableFrames = read / blockAlign;
            }

            for (var ch = 0; ch < displayChannels; ch++)
            {
                for (var i = 0; i < FftSize; i++)
                {
                    var sample = 0f;
                    var frameIdx = sourceBaseFrameOffset + i;
                    if (frameIdx >= 0 && frameIdx < availableFrames)
                    {
                        var offset = frameIdx * blockAlign + ch * bytesPerSample;
                        if (offset + bytesPerSample <= sourceBytes.Length)
                        {
                            sample = ReadSample(sourceBytes, offset, format);
                        }
                    }

                    real[i] = sample * HannWindow[i];
                    imag[i] = 0;
                }

                ComputeFftInPlace(real, imag);

                const double normFactor = 2.0 / FftSize;
                for (var bin = 0; bin <= HalfFft; bin++)
                {
                    var re = bin == HalfFft ? real[0] : real[bin];
                    var im = bin == HalfFft ? 0.0 : imag[bin];
                    var mag = Math.Sqrt(re * re + im * im) * normFactor;
                    magDb[bin] = mag <= 1e-9 ? -120.0 : 20.0 * Math.Log10(mag);
                }

                var channelTopRow = ch * (ChannelFreqRows + ChannelDividerPx);
                for (var row = 0; row < ChannelFreqRows; row++)
                {
                    var (binStart, binEnd) = binMap[row];
                    var peakDb = -120.0;
                    for (var b = binStart; b <= binEnd; b++)
                    {
                        if (magDb[b] > peakDb)
                        {
                            peakDb = magDb[b];
                        }
                    }

                    // Gentle perceptual lift for upper frequencies so 16-22kHz lossless detail stands out clearly
                    var freqTilt = (1.0 - row / (double)ChannelFreqRows) * 8.0;
                    var norm = Math.Clamp((peakDb + freqTilt - MinDb) / (MaxDb - MinDb), 0.0, 1.0);
                    var lutIdx = Math.Clamp((int)Math.Round(norm * 255.0), 0, 255);
                    pixels[(channelTopRow + row) * columns + col] = RxThermalLut[lutIdx];
                }
            }
        }

        if (displayChannels == 2)
        {
            for (var r = ChannelFreqRows; r < ChannelFreqRows + ChannelDividerPx; r++)
            {
                var rowOffset = r * columns;
                for (var col = 0; col < columns; col++)
                {
                    pixels[rowOffset + col] = 0xFF0A0C10;
                }
            }
        }

        var bitmap = BitmapSource.Create(
            columns,
            bitmapHeight,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            columns * 4);
        bitmap.Freeze();

        return new SpectrogramRegionData(bitmap, sampleRate, displayChannels, linearScale, viewStart, viewEnd);
    }

    private static (int StartBin, int EndBin)[] BuildLinearFrequencyBinMap(int rows)
    {
        var map = new (int, int)[rows];
        for (var row = 0; row < rows; row++)
        {
            // Row 0 = Nyquist (HalfFft), Row rows-1 = DC (0 Hz)
            var tHigh = 1.0 - row / (double)rows;
            var tLow = 1.0 - (row + 1) / (double)rows;

            var bLow = Math.Clamp((int)Math.Floor(tLow * HalfFft), 0, HalfFft - 1);
            var bHigh = Math.Clamp((int)Math.Ceiling(tHigh * HalfFft), bLow, HalfFft - 1);
            map[row] = (bLow, bHigh);
        }

        return map;
    }

    private static (int StartBin, int EndBin)[] BuildLogFrequencyBinMap(int rows, int sampleRate)
    {
        var map = new (int, int)[rows];
        var nyquist = sampleRate / 2.0;
        const double minFreq = 35.0;
        var logMin = Math.Log(minFreq);
        var logMax = Math.Log(nyquist);

        for (var row = 0; row < rows; row++)
        {
            var tHigh = 1.0 - row / (double)rows;
            var tLow = 1.0 - (row + 1) / (double)rows;

            var fLow = Math.Exp(logMin + (logMax - logMin) * tLow);
            var fHigh = Math.Exp(logMin + (logMax - logMin) * tHigh);

            var bLow = Math.Clamp((int)Math.Floor(fLow * FftSize / sampleRate), 1, HalfFft - 1);
            var bHigh = Math.Clamp((int)Math.Ceiling(fHigh * FftSize / sampleRate), bLow, HalfFft - 1);
            map[row] = (bLow, bHigh);
        }

        return map;
    }

    private static void ComputeFftInPlace(double[] real, double[] imag)
    {
        var n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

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

    private static uint[] BuildRxThermalLut()
    {
        (double Pos, byte R, byte G, byte B)[] stops =
        [
            (0.00, 4,   5,   10),
            (0.18, 18,  28,  54),
            (0.36, 72,  42,  26),
            (0.54, 166, 72,  14),
            (0.72, 234, 134, 24),
            (0.88, 252, 214, 86),
            (1.00, 255, 252, 224)
        ];

        var lut = new uint[256];
        for (var i = 0; i < 256; i++)
        {
            var t = i / 255.0;
            var s0 = stops[0];
            var s1 = stops[^1];
            for (var s = 0; s < stops.Length - 1; s++)
            {
                if (t >= stops[s].Pos && t <= stops[s + 1].Pos)
                {
                    s0 = stops[s];
                    s1 = stops[s + 1];
                    break;
                }
            }

            var span = Math.Max(0.0001, s1.Pos - s0.Pos);
            var f = Math.Clamp((t - s0.Pos) / span, 0.0, 1.0);
            var r = (byte)Math.Round(s0.R + (s1.R - s0.R) * f);
            var g = (byte)Math.Round(s0.G + (s1.G - s0.G) * f);
            var b = (byte)Math.Round(s0.B + (s1.B - s0.B) * f);
            lut[i] = (0xFFu << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        return lut;
    }

    private static float ReadSample(byte[] buffer, int offset, WaveFormat format)
    {
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            return Math.Clamp(BitConverter.ToSingle(buffer, offset), -1f, 1f);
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
}

public sealed record SpectrogramData(BitmapSource? Bitmap, int SampleRate, int ChannelCount, bool IsLinearScale);

public sealed record SpectrogramRegionData(
    BitmapSource? Bitmap,
    int SampleRate,
    int ChannelCount,
    bool IsLinearScale,
    double ViewStart,
    double ViewEnd);
