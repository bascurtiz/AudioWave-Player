using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using NAudio.Wave;
using AudioWavePlayer.Models;

namespace AudioWavePlayer.Services;

public sealed class FfmpegService
{
    private static readonly string[] SupportedExtensions =
    [
        ".wav", ".mp3", ".m4a", ".flac", ".ogg", ".opus", ".aac", ".aif", ".aiff", ".wma",
        ".mp4", ".mkv", ".mov", ".webm", ".avi", ".m4v",
        ".mid", ".midi"
    ];
    private const string DecodeCacheVersion = "pcm-s16le-native-sr-source-channels-v6";
    private const string WaveformCacheVersion = "waveform-channels-rms-peak-v5";
    private const int WaveformCacheMagic = 0x46574150;
    private const int WaveformPeakPoints = 24000;
    private const int WaveformRmsPoints = 12000;
    private const int MaxWaveformSampleFrames = 1_200_000;
    private const float ClipThreshold = 0.999f;
    private readonly string _ffmpegPath;

    public FfmpegService()
    {
        _ffmpegPath = ResolveExecutable("ffmpeg.exe")
            ?? throw new FileNotFoundException("ffmpeg.exe was not found. Put it near the app in ./ffmpeg/ffmpeg.exe or add FFmpeg to PATH.");
    }

    public static bool IsSupported(string path)
    {
        var extension = Path.GetExtension(path);
        return SupportedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsBrowsableFile(string path) =>
        IsSupported(path) || ArchiveAudioService.IsArchive(path);

    public async Task<string> DecodeToPortableWavAsync(string sourcePath, CancellationToken cancellationToken)
    {
        var outputPath = GetCachePath(sourcePath);
        if (File.Exists(outputPath) && IsPlaybackCompatibleWav(outputPath))
        {
            return outputPath;
        }

        if (File.Exists(outputPath))
        {
            File.Delete(outputPath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        if (MidiPreviewService.IsMidi(sourcePath))
        {
            await MidiPreviewService.RenderMidiToWavAsync(sourcePath, outputPath, cancellationToken);
            if (!File.Exists(outputPath))
            {
                throw new InvalidOperationException("MIDI preview synthesis failed to produce audio.");
            }

            return outputPath;
        }

        var result = await RunAsync(
            _ffmpegPath,
            ["-hide_banner", "-y", "-i", sourcePath, "-vn", "-map", "0:a:0", "-map_metadata", "-1", "-acodec", "pcm_s16le", "-f", "wav", outputPath],
            cancellationToken);
        if (result.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException($"FFmpeg failed to decode the file.{Environment.NewLine}{result.Error}");
        }

        return outputPath;
    }

    public async Task<List<string>> ExtractMultiSlicesToWavAsync(
        string sourcePath,
        IReadOnlyList<(string Label, TimeSpan Start, TimeSpan End)> slices,
        string outputDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDirectory);
        var exported = new List<string>(slices.Count);

        for (var i = 0; i < slices.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (label, start, end) = slices[i];
            if (end <= start + TimeSpan.FromMilliseconds(15))
            {
                continue;
            }

            var safeLabel = string.IsNullOrWhiteSpace(label) ? $"Slice_{i + 1:00}" : label.Trim();
            foreach (var bad in Path.GetInvalidFileNameChars())
            {
                safeLabel = safeLabel.Replace(bad, '_');
            }

            var fileName = $"{i + 1:00}_{safeLabel}.wav";
            var outPath = Path.Combine(outputDirectory, fileName);
            await ExtractSliceToWavAsync(sourcePath, start, end, outPath, cancellationToken);
            exported.Add(outPath);
        }

        return exported;
    }

    public async Task<string> ExtractSliceToWavAsync(
        string sourcePath,
        TimeSpan start,
        TimeSpan end,
        string outputPath,
        CancellationToken cancellationToken)
    {
        if (end <= start)
        {
            throw new ArgumentException("Slice end time must be greater than start time.");
        }

        var duration = end - start;
        var outDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var startSeconds = start.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);
        var durationSeconds = duration.TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture);

        var result = await RunAsync(
            _ffmpegPath,
            [
                "-hide_banner", "-y",
                "-i", sourcePath,
                "-ss", startSeconds,
                "-t", durationSeconds,
                "-vn",
                "-acodec", "pcm_s16le",
                "-f", "wav",
                outputPath
            ],
            cancellationToken);

        if (result.ExitCode != 0 || !File.Exists(outputPath))
        {
            throw new InvalidOperationException($"FFmpeg failed to extract audio slice.{Environment.NewLine}{result.Error}");
        }

        return outputPath;
    }

    public static string GenerateSliceFileName(string sourcePath, TimeSpan start, TimeSpan end)
    {
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            baseName = baseName.Replace(invalid, '_');
        }

        var startTag = $"{(int)start.TotalMinutes}m{start.Seconds:00}s{start.Milliseconds:000}";
        var endTag = $"{(int)end.TotalMinutes}m{end.Seconds:00}s{end.Milliseconds:000}";
        return $"{baseName}_{startTag}-{endTag}.wav";
    }

    public static string GetTempSlicePath(string sourcePath, TimeSpan start, TimeSpan end)
    {
        var fileName = GenerateSliceFileName(sourcePath, start, end);
        var slicesRoot = ResolveSliceCacheRoot();
        return Path.Combine(slicesRoot, fileName);
    }

    public AudioTrackInfo ReadTrackInfo(string originalPath, string decodedWavPath)
    {
        var infoPath = Path.GetExtension(originalPath).Equals(".wav", StringComparison.OrdinalIgnoreCase)
            ? originalPath
            : decodedWavPath;
        using var reader = new WaveFileReader(infoPath);
        var duration = reader.TotalTime;
        var sampleRate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        var bits = reader.WaveFormat.BitsPerSample;
        var sizeBytes = new FileInfo(originalPath).Length;
        var bitrate = duration.TotalSeconds <= 0
            ? 0
            : (int)Math.Round(sizeBytes * 8d / duration.TotalSeconds / 1000d);

        return new AudioTrackInfo(
            Path.GetFileName(originalPath),
            Path.GetExtension(originalPath),
            sizeBytes,
            duration,
            sampleRate,
            channels,
            bits,
            bitrate,
            IsVariableBitrateMp3(originalPath));
    }

    public WaveformCacheData GetOrBuildWaveformData(string sourcePath, string decodedWavPath, CancellationToken cancellationToken)
    {
        var cachePath = GetWaveformCachePath(sourcePath);
        if (TryReadWaveformCache(cachePath, out var cached))
        {
            return cached;
        }

        var data = BuildWaveformData(decodedWavPath, cancellationToken);
        WriteWaveformCache(cachePath, data);
        return data;
    }

    public WaveformCacheData BuildWaveformData(string decodedWavPath, CancellationToken cancellationToken)
    {
        using var reader = new WaveFileReader(decodedWavPath);
        EnsureSupportedWaveformFormat(reader.WaveFormat);

        var sourceChannels = reader.WaveFormat.Channels;
        var rmsChannels = Math.Min(2, sourceChannels);
        var bytesPerSample = reader.WaveFormat.BitsPerSample / 8;
        var totalFrames = reader.Length / reader.BlockAlign;
        var peakFramesPerPoint = Math.Max(1, totalFrames / WaveformPeakPoints);
        var rmsFramesPerPoint = Math.Max(1, totalFrames / WaveformRmsPoints);
        var sampleStride = GetWaveformSampleStride(totalFrames, peakFramesPerPoint, rmsFramesPerPoint);
        var buffer = new byte[Math.Min(reader.BlockAlign * 16_384, 1024 * 256)];
        var peaks = new List<float>((int)Math.Min(WaveformPeakPoints, totalFrames) * sourceChannels * 2);
        var rmsLevels = new List<float>((int)Math.Min(WaveformRmsPoints, totalFrames) * 2);
        var peakLevels = new List<float>((int)Math.Min(WaveformRmsPoints, totalFrames) * 2);

        long globalFrame = 0;
        long nextSampleFrame = 0;
        long peakBucket = -1;
        long rmsBucket = -1;
        var peakMins = new float[sourceChannels];
        var peakMaxes = new float[sourceChannels];
        var rmsSums = new double[2];
        var bucketPeaks = new float[2];
        long rmsSamples = 0;

        float overallPeak = 0f;
        double overallSumSq = 0;
        long overallSampleCount = 0;
        long clipCount = 0;

        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var framesRead = read / reader.BlockAlign;
            for (var frame = 0; frame < framesRead; frame++, globalFrame++)
            {
                if (globalFrame < nextSampleFrame)
                {
                    continue;
                }

                nextSampleFrame = globalFrame + sampleStride;
                var leftSample = 0f;
                var rightSample = 0f;
                for (var channel = 0; channel < sourceChannels; channel++)
                {
                    var offset = frame * reader.BlockAlign + channel * bytesPerSample;
                    var sample = ReadSample(buffer, offset, reader.WaveFormat);
                    var absSample = Math.Abs(sample);
                    if (absSample > overallPeak)
                    {
                        overallPeak = absSample;
                    }

                    if (absSample >= ClipThreshold)
                    {
                        clipCount++;
                    }

                    overallSumSq += sample * sample;
                    overallSampleCount++;

                    if (channel == 0)
                    {
                        leftSample = sample;
                    }
                    else if (channel == 1 && rmsChannels > 1)
                    {
                        rightSample = sample;
                    }
                }

                if (sourceChannels == 1)
                {
                    rightSample = leftSample;
                }

                var currentPeakBucket = globalFrame / peakFramesPerPoint;
                if (currentPeakBucket != peakBucket)
                {
                    if (peakBucket >= 0)
                    {
                        AddPeakBucket(peaks, peakMins, peakMaxes);
                    }

                    peakBucket = currentPeakBucket;
                    ReadFramePeaks(buffer, frame, reader.BlockAlign, bytesPerSample, reader.WaveFormat, peakMins, peakMaxes);
                }
                else
                {
                    AccumulateFramePeaks(buffer, frame, reader.BlockAlign, bytesPerSample, reader.WaveFormat, peakMins, peakMaxes);
                }

                var currentRmsBucket = globalFrame / rmsFramesPerPoint;
                if (currentRmsBucket != rmsBucket)
                {
                    if (rmsBucket >= 0 && rmsSamples > 0)
                    {
                        AddRmsLevel(rmsLevels, rmsSums, rmsSamples);
                        peakLevels.Add(Math.Clamp(bucketPeaks[0], 0, 1));
                        peakLevels.Add(Math.Clamp(bucketPeaks[1], 0, 1));
                    }

                    rmsBucket = currentRmsBucket;
                    Array.Clear(rmsSums);
                    Array.Clear(bucketPeaks);
                    rmsSamples = 0;
                }

                rmsSums[0] += leftSample * leftSample;
                rmsSums[1] += rightSample * rightSample;
                bucketPeaks[0] = Math.Max(bucketPeaks[0], Math.Abs(leftSample));
                bucketPeaks[1] = Math.Max(bucketPeaks[1], Math.Abs(rightSample));
                rmsSamples++;
            }
        }

        if (peakBucket >= 0)
        {
            AddPeakBucket(peaks, peakMins, peakMaxes);
        }

        if (rmsSamples > 0)
        {
            AddRmsLevel(rmsLevels, rmsSums, rmsSamples);
            peakLevels.Add(Math.Clamp(bucketPeaks[0], 0, 1));
            peakLevels.Add(Math.Clamp(bucketPeaks[1], 0, 1));
        }

        var trackPeakDb = overallPeak <= 0.000001f ? -96.0 : 20.0 * Math.Log10(overallPeak);
        var integratedRms = overallSampleCount > 0 ? Math.Sqrt(overallSumSq / overallSampleCount) : 0.0;
        var trackRmsDb = integratedRms <= 0.000001 ? -96.0 : 20.0 * Math.Log10(integratedRms);

        return new WaveformCacheData(
            peaks.ToArray(),
            sourceChannels,
            rmsLevels.ToArray(),
            peakLevels.ToArray(),
            trackPeakDb,
            trackRmsDb,
            clipCount);
    }

    private static void ReadFramePeaks(
        byte[] buffer,
        int frame,
        int blockAlign,
        int bytesPerSample,
        WaveFormat format,
        float[] mins,
        float[] maxes)
    {
        for (var channel = 0; channel < mins.Length; channel++)
        {
            var offset = frame * blockAlign + channel * bytesPerSample;
            var sample = ReadSample(buffer, offset, format);
            mins[channel] = sample;
            maxes[channel] = sample;
        }
    }

    private static void AccumulateFramePeaks(
        byte[] buffer,
        int frame,
        int blockAlign,
        int bytesPerSample,
        WaveFormat format,
        float[] mins,
        float[] maxes)
    {
        for (var channel = 0; channel < mins.Length; channel++)
        {
            var offset = frame * blockAlign + channel * bytesPerSample;
            var sample = ReadSample(buffer, offset, format);
            mins[channel] = Math.Min(mins[channel], sample);
            maxes[channel] = Math.Max(maxes[channel], sample);
        }
    }

    private static void AddPeakBucket(List<float> peaks, float[] mins, float[] maxes)
    {
        for (var channel = 0; channel < mins.Length; channel++)
        {
            peaks.Add(mins[channel]);
            peaks.Add(maxes[channel]);
        }
    }

    private static long GetWaveformSampleStride(long totalFrames, long peakFramesPerPoint, long rmsFramesPerPoint)
    {
        var stride = Math.Max(1, totalFrames / MaxWaveformSampleFrames);
        var bucketLimit = Math.Max(1, Math.Min(peakFramesPerPoint, rmsFramesPerPoint) / 2);
        return Math.Clamp(stride, 1, bucketLimit);
    }

    private static void AddRmsLevel(List<float> levels, double[] sums, long frames)
    {
        var left = Math.Sqrt(sums[0] / frames);
        var right = Math.Sqrt(sums[1] / frames);
        levels.Add((float)Math.Clamp(left, 0, 1));
        levels.Add((float)Math.Clamp(right, 0, 1));
    }

    private static void EnsureSupportedWaveformFormat(WaveFormat format)
    {
        var isPcm = format.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.Extensible;
        var isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat;
        var supportedBits = format.BitsPerSample is 16 or 24 or 32;

        if ((!isPcm && !isFloat) || !supportedBits)
        {
            throw new InvalidOperationException($"Unsupported decoded WAV format: {format.Encoding}, {format.BitsPerSample}-bit.");
        }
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

    private static string GetCachePath(string sourcePath)
    {
        var fileInfo = new FileInfo(sourcePath);
        var input = $"{DecodeCacheVersion}|{fileInfo.FullName}|{fileInfo.Length}|{fileInfo.LastWriteTimeUtc.Ticks}";
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input)))[..16];
        var cacheRoot = ResolveCacheRoot();
        return Path.Combine(cacheRoot, $"{hash}.wav");
    }

    private static string GetWaveformCachePath(string sourcePath)
    {
        var fileInfo = new FileInfo(sourcePath);
        var input = $"{WaveformCacheVersion}|{fileInfo.FullName}|{fileInfo.Length}|{fileInfo.LastWriteTimeUtc.Ticks}";
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(input)))[..16];
        return Path.Combine(ResolveWaveformCacheRoot(), $"{hash}.awf");
    }

    private static bool TryReadWaveformCache(string cachePath, out WaveformCacheData data)
    {
        data = new WaveformCacheData([], 1, [], [], -96, -96, 0);
        try
        {
            if (!File.Exists(cachePath))
            {
                return false;
            }

            using var stream = File.OpenRead(cachePath);
            using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != WaveformCacheMagic)
            {
                return false;
            }

            var version = reader.ReadString();
            if (version != WaveformCacheVersion)
            {
                return false;
            }

            var peakChannels = reader.ReadInt32();
            if (peakChannels <= 0 || peakChannels > 64)
            {
                return false;
            }

            var peaks = ReadFloatArray(reader);
            var rmsLevels = ReadFloatArray(reader);
            var peakLevels = ReadFloatArray(reader);
            var trackPeakDb = reader.ReadDouble();
            var trackRmsDb = reader.ReadDouble();
            var clipCount = reader.ReadInt64();
            data = new WaveformCacheData(peaks, peakChannels, rmsLevels, peakLevels, trackPeakDb, trackRmsDb, clipCount);
            return peaks.Length > 0 && peaks.Length % (peakChannels * 2) == 0 && rmsLevels.Length > 0 && peakLevels.Length == rmsLevels.Length;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteWaveformCache(string cachePath, WaveformCacheData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            using var stream = File.Create(cachePath);
            using var writer = new BinaryWriter(stream);
            writer.Write(WaveformCacheMagic);
            writer.Write(WaveformCacheVersion);
            writer.Write(data.PeakChannels);
            WriteFloatArray(writer, data.Peaks);
            WriteFloatArray(writer, data.RmsLevels);
            WriteFloatArray(writer, data.PeakLevels);
            writer.Write(data.TrackPeakDb);
            writer.Write(data.TrackRmsDb);
            writer.Write(data.ClipSampleCount);
        }
        catch
        {
            // Waveform cache is an optimization; playback must not depend on it.
        }
    }

    private static float[] ReadFloatArray(BinaryReader reader)
    {
        var length = reader.ReadInt32();
        if (length <= 0 || length > 2_000_000)
        {
            throw new InvalidDataException("Invalid waveform cache length.");
        }

        var values = new float[length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = reader.ReadSingle();
        }

        return values;
    }

    private static void WriteFloatArray(BinaryWriter writer, float[] values)
    {
        writer.Write(values.Length);
        foreach (var value in values)
        {
            writer.Write(value);
        }
    }

    private static bool IsPlaybackCompatibleWav(string path)
    {
        try
        {
            using var reader = new WaveFileReader(path);
            return reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm &&
                   reader.WaveFormat.BitsPerSample == 16 &&
                   reader.WaveFormat.Channels > 0 &&
                   reader.WaveFormat.SampleRate >= 8000;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsVariableBitrateMp3(string path)
    {
        if (!Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var data = File.ReadAllBytes(path);
            var offset = SkipId3v2(data);
            for (var i = offset; i < data.Length - 4; i++)
            {
                if (data[i] != 0xFF || (data[i + 1] & 0xE0) != 0xE0)
                {
                    continue;
                }

                var versionBits = (data[i + 1] >> 3) & 0x03;
                var layerBits = (data[i + 1] >> 1) & 0x03;
                if (versionBits == 1 || layerBits != 1)
                {
                    continue;
                }

                var channelMode = (data[i + 3] >> 6) & 0x03;
                var isMpeg1 = versionBits == 3;
                var sideInfoSize = isMpeg1
                    ? channelMode == 3 ? 17 : 32
                    : channelMode == 3 ? 9 : 17;
                var xingOffset = i + 4 + sideInfoSize;

                if (HasAscii(data, xingOffset, "Xing") || HasAscii(data, xingOffset, "Info"))
                {
                    return HasAscii(data, xingOffset, "Xing");
                }

                if (HasAscii(data, i + 4 + 32, "VBRI"))
                {
                    return true;
                }

                return false;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static int SkipId3v2(byte[] data)
    {
        if (data.Length < 10 ||
            data[0] != 'I' ||
            data[1] != 'D' ||
            data[2] != '3')
        {
            return 0;
        }

        var size =
            ((data[6] & 0x7F) << 21) |
            ((data[7] & 0x7F) << 14) |
            ((data[8] & 0x7F) << 7) |
            (data[9] & 0x7F);
        return Math.Min(data.Length, 10 + size);
    }

    private static bool HasAscii(byte[] data, int offset, string value)
    {
        if (offset < 0 || offset + value.Length > data.Length)
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            if (data[offset + i] != value[i])
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveCacheRoot()
    {
        var portableCache = Path.Combine(AppContext.BaseDirectory, "cache", "decoded");
        try
        {
            Directory.CreateDirectory(portableCache);
            return portableCache;
        }
        catch
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer", "decoded");
        }
    }

    private static string ResolveSliceCacheRoot()
    {
        var portableCache = Path.Combine(AppContext.BaseDirectory, "cache", "slices");
        try
        {
            Directory.CreateDirectory(portableCache);
            return portableCache;
        }
        catch
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer", "slices");
        }
    }

    public void ClearWaveformCache()
    {
        var cacheRoot = ResolveWaveformCacheRoot();
        try
        {
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(cacheRoot, true);
            }
        }
        catch
        {
            // Best effort cleanup on app shutdown.
        }
    }

    private static string ResolveWaveformCacheRoot()
    {
        var portableCache = Path.Combine(AppContext.BaseDirectory, "cache", "waveforms");
        try
        {
            Directory.CreateDirectory(portableCache);
            return portableCache;
        }
        catch
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioWavePlayer", "waveforms");
        }
    }

    private static string? ResolveExecutable(string fileName)
    {
        var baseDirectory = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDirectory, "ffmpeg", fileName),
            Path.Combine(baseDirectory, fileName),
            Path.Combine(Environment.CurrentDirectory, "ffmpeg", fileName),
            Path.Combine(Environment.CurrentDirectory, fileName)
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (var directory in path.Split(Path.PathSeparator))
        {
            try
            {
                var candidate = Path.Combine(directory, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }

    private static async Task<ProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start FFmpeg.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error);

    public sealed record WaveformCacheData(
        float[] Peaks,
        int PeakChannels,
        float[] RmsLevels,
        float[] PeakLevels,
        double TrackPeakDb,
        double TrackRmsDb,
        long ClipSampleCount);
}
