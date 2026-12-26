using System.Threading;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Thread-safe, non-blocking read-ahead PCM ring buffer that isolates real-time audio playback
/// and UI seeking from disk seeks, codec decoding stalls, UI theme switches, and heavy folder scans.
/// </summary>
public sealed class AsyncReadAheadSampleProvider : ISampleProvider, IDisposable
{
    private readonly WaveStream _reader;
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly float[] _ring;
    private readonly float[] _scratch;
    private readonly object _ringLock = new();
    private readonly AutoResetEvent _wakePump = new(initialState: true);
    private readonly ManualResetEventSlim _hasData = new(initialState: false);
    private readonly Thread _pumpThread;

    private int _readPos;
    private int _writePos;
    private int _count;
    private bool _endOfSource;
    private bool _reachedEndOfPlayback;
    private TimeSpan? _pendingSeek;
    private int _seekGeneration;
    private volatile bool _disposed;

    public AsyncReadAheadSampleProvider(WaveStream reader, ISampleProvider source, double bufferSeconds = 1.0)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        WaveFormat = source.WaveFormat;
        _channels = Math.Max(1, WaveFormat.Channels);

        var capacityFrames = Math.Max(4096, (int)Math.Round(WaveFormat.SampleRate * bufferSeconds));
        _ring = new float[capacityFrames * _channels];
        _scratch = new float[2048 * _channels];

        _pumpThread = new Thread(PumpLoop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "AudioWave-ReadAhead"
        };
        _pumpThread.Start();
    }

    public WaveFormat WaveFormat { get; }

    public bool ReachedEndOfStream
    {
        get
        {
            lock (_ringLock)
            {
                return _reachedEndOfPlayback;
            }
        }
    }

    /// <summary>
    /// Non-blocking seek: schedules the seek for the background pump thread and flushes the ring buffer
    /// immediately so the UI thread can never stall or deadlock on codec/disk seeks.
    /// </summary>
    public void Seek(TimeSpan position)
    {
        if (_disposed)
        {
            return;
        }

        lock (_ringLock)
        {
            _pendingSeek = position;
            _seekGeneration++;
            _readPos = 0;
            _writePos = 0;
            _count = 0;
            _endOfSource = false;
            _reachedEndOfPlayback = false;
            _hasData.Reset();
        }

        _wakePump.Set();
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var alignedCount = (count / _channels) * _channels;
        if (alignedCount <= 0 || _disposed)
        {
            return 0;
        }

        var totalRead = 0;
        var attempts = 0;

        while (totalRead < alignedCount && !_disposed)
        {
            bool shouldWait = false;
            lock (_ringLock)
            {
                if (_count > 0)
                {
                    var toCopy = Math.Min(alignedCount - totalRead, _count);
                    var firstPart = Math.Min(toCopy, _ring.Length - _readPos);
                    var dstBase = offset + totalRead;
                    for (var i = 0; i < firstPart; i++)
                    {
                        buffer[dstBase + i] = _ring[_readPos + i];
                    }

                    if (toCopy > firstPart)
                    {
                        var secondPart = toCopy - firstPart;
                        var dstSecond = dstBase + firstPart;
                        for (var i = 0; i < secondPart; i++)
                        {
                            buffer[dstSecond + i] = _ring[i];
                        }
                    }

                    _readPos = (_readPos + toCopy) % _ring.Length;
                    _count -= toCopy;
                    totalRead += toCopy;

                    if (_count == 0)
                    {
                        _hasData.Reset();
                    }
                }
                else if (_endOfSource && _pendingSeek is null)
                {
                    _reachedEndOfPlayback = true;
                    break;
                }
                else
                {
                    shouldWait = true;
                }
            }

            _wakePump.Set();

            if (shouldWait)
            {
                if (attempts < 2 && _hasData.Wait(15))
                {
                    attempts++;
                    continue;
                }

                // Output silence rather than returning 0 prematurely during a seek refill or disk hiccup.
                for (var i = offset + totalRead; i < offset + alignedCount; i++)
                {
                    buffer[i] = 0f;
                }

                return alignedCount;
            }
        }

        return totalRead;
    }

    private void PumpLoop()
    {
        while (!_disposed)
        {
            TimeSpan? seekTarget;
            int generation;
            int freeSpace;
            bool isEof;

            lock (_ringLock)
            {
                seekTarget = _pendingSeek;
                _pendingSeek = null;
                generation = _seekGeneration;
                freeSpace = _ring.Length - _count;
                isEof = _endOfSource;
            }

            if (seekTarget.HasValue)
            {
                try
                {
                    _reader.CurrentTime = seekTarget.Value;
                }
                catch
                {
                    // Ignore transient seek failures.
                }

                continue;
            }

            if (isEof || freeSpace < _channels * 512)
            {
                _wakePump.WaitOne(25);
                continue;
            }

            var toRequest = Math.Min(_scratch.Length, (freeSpace / _channels) * _channels);
            if (toRequest <= 0)
            {
                _wakePump.WaitOne(15);
                continue;
            }

            int samplesRead;
            try
            {
                samplesRead = _source.Read(_scratch, 0, toRequest);
            }
            catch
            {
                samplesRead = 0;
            }

            lock (_ringLock)
            {
                // Discard stale audio if a newer Seek() arrived while we were decoding.
                if (generation != _seekGeneration || _pendingSeek.HasValue)
                {
                    continue;
                }

                if (samplesRead <= 0)
                {
                    _endOfSource = true;
                    _hasData.Set();
                    continue;
                }

                var availableFree = _ring.Length - _count;
                var toStore = Math.Min(samplesRead, availableFree);
                if (toStore > 0)
                {
                    var firstPart = Math.Min(toStore, _ring.Length - _writePos);
                    Array.Copy(_scratch, 0, _ring, _writePos, firstPart);
                    if (toStore > firstPart)
                    {
                        Array.Copy(_scratch, firstPart, _ring, 0, toStore - firstPart);
                    }

                    _writePos = (_writePos + toStore) % _ring.Length;
                    _count += toStore;
                    _hasData.Set();
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wakePump.Set();
        _hasData.Set();
        try
        {
            _pumpThread.Join(300);
        }
        catch
        {
            // Ignore shutdown join issues.
        }

        _wakePump.Dispose();
        _hasData.Dispose();
    }
}
