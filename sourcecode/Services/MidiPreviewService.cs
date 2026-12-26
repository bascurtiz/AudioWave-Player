using System.IO;
using NAudio.Midi;
using NAudio.Wave;

namespace AudioWavePlayer.Services;

/// <summary>
/// Pure C# polyphonic MIDI preview synthesizer using NAudio.Midi.
/// Renders SMF Type 0 / Type 1 (.mid / .midi) files directly into a 44.1 kHz stereo WAV
/// with General MIDI instrument families, stereo panning, tempo-map timing, and Channel 10 drums.
/// </summary>
public static class MidiPreviewService
{
    private const int SampleRate = 44100;
    private const double MaxDurationSeconds = 600.0;

    public static bool IsMidi(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".mid", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".midi", StringComparison.OrdinalIgnoreCase);
    }

    public static Task RenderMidiToWavAsync(string midiPath, string outputWavPath, CancellationToken cancellationToken)
    {
        return Task.Run(() => RenderMidiToWav(midiPath, outputWavPath, cancellationToken), cancellationToken);
    }

    public static void RenderMidiToWav(string midiPath, string outputWavPath, CancellationToken cancellationToken)
    {
        var midi = new MidiFile(midiPath, strictChecking: false);
        var ticksPerQuarter = Math.Max(1, midi.DeltaTicksPerQuarterNote);

        // 1. Collect tempo map across all tracks
        var tempoEvents = new List<(long Tick, int MicrosecondsPerQuarter)> { (0, 500000) };
        for (var t = 0; t < midi.Tracks; t++)
        {
            foreach (var ev in midi.Events[t])
            {
                if (ev is TempoEvent te)
                {
                    tempoEvents.Add((te.AbsoluteTime, Math.Max(10000, te.MicrosecondsPerQuarterNote)));
                }
            }
        }

        tempoEvents.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        var tempoMap = BuildTempoMap(tempoEvents, ticksPerQuarter);

        // 2. Extract note events with program & pan state per channel
        var notes = new List<RenderedNote>(1024);
        var programByChannel = new int[16];
        var panByChannel = new float[16];
        for (var i = 0; i < 16; i++) panByChannel[i] = 0.5f;

        for (var t = 0; t < midi.Tracks; t++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var openNotes = new Dictionary<(int Ch, int Note), (double StartSec, int Velocity, int Program, float Pan)>();

            foreach (var ev in midi.Events[t])
            {
                var ch = Math.Clamp(ev.Channel - 1, 0, 15);
                if (ev is PatchChangeEvent pc)
                {
                    programByChannel[ch] = pc.Patch;
                }
                else if (ev is ControlChangeEvent cc && cc.Controller == MidiController.Pan)
                {
                    panByChannel[ch] = Math.Clamp(cc.ControllerValue / 127.0f, 0f, 1f);
                }
                else if (ev is NoteOnEvent noteOn && noteOn.Velocity > 0)
                {
                    var startSec = TickToSeconds(noteOn.AbsoluteTime, tempoMap, ticksPerQuarter);
                    if (startSec > MaxDurationSeconds) continue;

                    double endSec;
                    if (noteOn.OffEvent is not null)
                    {
                        endSec = TickToSeconds(noteOn.OffEvent.AbsoluteTime, tempoMap, ticksPerQuarter);
                        var dur = Math.Clamp(endSec - startSec, 0.04, 10.0);
                        notes.Add(new RenderedNote(ch, noteOn.NoteNumber, noteOn.Velocity / 127f, programByChannel[ch], panByChannel[ch], startSec, dur));
                    }
                    else
                    {
                        openNotes[(ch, noteOn.NoteNumber)] = (startSec, noteOn.Velocity, programByChannel[ch], panByChannel[ch]);
                    }
                }
                else if (ev is NoteEvent noteOff && (noteOff.CommandCode == MidiCommandCode.NoteOff || (noteOff.CommandCode == MidiCommandCode.NoteOn && noteOff.Velocity == 0)))
                {
                    var key = (ch, noteOff.NoteNumber);
                    if (openNotes.Remove(key, out var started))
                    {
                        var endSec = TickToSeconds(noteOff.AbsoluteTime, tempoMap, ticksPerQuarter);
                        var dur = Math.Clamp(endSec - started.StartSec, 0.04, 10.0);
                        notes.Add(new RenderedNote(ch, noteOff.NoteNumber, started.Velocity / 127f, started.Program, started.Pan, started.StartSec, dur));
                    }
                }
            }

            foreach (var (key, started) in openNotes)
            {
                notes.Add(new RenderedNote(key.Ch, key.Note, started.Velocity / 127f, started.Program, started.Pan, started.StartSec, 0.5));
            }
        }

        var totalSeconds = notes.Count == 0
            ? 2.0
            : Math.Clamp(notes.Max(n => n.StartSec + n.DurationSec) + 0.65, 1.0, MaxDurationSeconds);

        var totalFrames = (int)Math.Ceiling(totalSeconds * SampleRate);
        var mixL = new float[totalFrames];
        var mixR = new float[totalFrames];

        var rng = new Random(1337);

        foreach (var note in notes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var startFrame = Math.Clamp((int)(note.StartSec * SampleRate), 0, totalFrames - 1);
            var panAngle = note.Pan * (MathF.PI * 0.5f);
            var gainL = MathF.Cos(panAngle) * note.Velocity * 0.16f;
            var gainR = MathF.Sin(panAngle) * note.Velocity * 0.16f;

            if (note.Channel == 9)
            {
                SynthesizeDrum(note.NoteNumber, startFrame, gainL * 1.4f, gainR * 1.4f, mixL, mixR, rng);
            }
            else
            {
                SynthesizeTone(note, startFrame, gainL, gainR, mixL, mixR);
            }
        }

        // Peak-normalize safely so MIDI previews always sit at a comfortable -2 dBFS headroom
        var peak = 0f;
        for (var i = 0; i < totalFrames; i++)
        {
            var aL = MathF.Abs(mixL[i]);
            var aR = MathF.Abs(mixR[i]);
            if (aL > peak) peak = aL;
            if (aR > peak) peak = aR;
        }

        var normScale = peak > 0.001f ? MathF.Min(2.5f, 0.79f / peak) : 1.0f;

        Directory.CreateDirectory(Path.GetDirectoryName(outputWavPath)!);
        using var writer = new WaveFileWriter(outputWavPath, new WaveFormat(SampleRate, 16, 2));
        var outChunk = new short[8192];
        var idx = 0;
        for (var f = 0; f < totalFrames; f++)
        {
            var l = Math.Clamp(mixL[f] * normScale, -1f, 1f);
            var r = Math.Clamp(mixR[f] * normScale, -1f, 1f);
            outChunk[idx++] = (short)(l * 32767f);
            outChunk[idx++] = (short)(r * 32767f);
            if (idx >= outChunk.Length)
            {
                writer.WriteSamples(outChunk, 0, idx);
                idx = 0;
            }
        }

        if (idx > 0)
        {
            writer.WriteSamples(outChunk, 0, idx);
        }
    }

    private static void SynthesizeTone(RenderedNote note, int startFrame, float gainL, float gainR, float[] mixL, float[] mixR)
    {
        var freq = 440.0 * Math.Pow(2.0, (note.NoteNumber - 69) / 12.0);
        var family = note.Program / 8; // GM family 0=Piano, 3=Guitar, 4=Bass, 5=Strings, 7=Brass, 10=Pad, etc.

        var attackSec = family is 5 or 6 or 11 ? 0.06 : 0.008;
        var releaseSec = family is 5 or 6 or 11 ? 0.35 : 0.16;
        var decayRate = family is 0 or 1 or 3 ? 2.4 : (family == 4 ? 3.0 : 0.45);
        var brightness = family is 7 or 10 or 3 ? 0.45f : 0.28f;

        var sustainFrames = Math.Max(1, (int)(note.DurationSec * SampleRate));
        var releaseFrames = Math.Max(1, (int)(releaseSec * SampleRate));
        var attackFrames = Math.Max(1, (int)(attackSec * SampleRate));
        var totalNoteFrames = Math.Min(mixL.Length - startFrame, sustainFrames + releaseFrames);

        var omega = (float)(2.0 * Math.PI * freq / SampleRate);
        var omega2 = omega * 2.0f;
        var omega3 = omega * 3.0f;
        var omegaDetune = omega * 1.003f;

        for (var i = 0; i < totalNoteFrames; i++)
        {
            float env;
            if (i < attackFrames)
            {
                env = i / (float)attackFrames;
            }
            else if (i < sustainFrames)
            {
                var tSec = (i - attackFrames) / (float)SampleRate;
                env = 0.35f + 0.65f * MathF.Exp(-(float)(tSec * decayRate));
            }
            else
            {
                var relT = (i - sustainFrames) / (float)releaseFrames;
                var endSus = 0.35f + 0.65f * MathF.Exp(-(float)(note.DurationSec * decayRate));
                env = endSus * (1.0f - relT);
            }

            // Warm harmonic additive voice with slight stereo detune on pads/strings
            var s = MathF.Sin(omega * i) * 0.68f
                  + MathF.Sin(omega2 * i) * brightness * 0.55f
                  + MathF.Sin(omega3 * i) * brightness * 0.25f;
            var sR = family is 5 or 6 or 11
                ? MathF.Sin(omegaDetune * i) * 0.68f + MathF.Sin(omega2 * i) * brightness * 0.55f
                : s;

            var pos = startFrame + i;
            mixL[pos] += s * env * gainL;
            mixR[pos] += sR * env * gainR;
        }
    }

    private static void SynthesizeDrum(int noteNumber, int startFrame, float gainL, float gainR, float[] mixL, float[] mixR, Random rng)
    {
        var maxLen = mixL.Length - startFrame;
        if (maxLen <= 16) return;

        if (noteNumber is 35 or 36) // Kick drum
        {
            var len = Math.Min(maxLen, (int)(0.22 * SampleRate));
            var phase = 0.0;
            for (var i = 0; i < len; i++)
            {
                var t = i / (double)SampleRate;
                var f = 48.0 + 125.0 * Math.Exp(-t * 36.0);
                phase += 2.0 * Math.PI * f / SampleRate;
                var env = (float)Math.Exp(-t * 14.0);
                var s = (float)Math.Sin(phase) * env * 1.35f;
                mixL[startFrame + i] += s * gainL;
                mixR[startFrame + i] += s * gainR;
            }
        }
        else if (noteNumber is 38 or 40 or 39) // Snare / Clap
        {
            var len = Math.Min(maxLen, (int)(0.18 * SampleRate));
            for (var i = 0; i < len; i++)
            {
                var t = i / (double)SampleRate;
                var body = Math.Sin(2.0 * Math.PI * 195.0 * t) * Math.Exp(-t * 24.0);
                var noise = (rng.NextDouble() * 2.0 - 1.0) * Math.Exp(-t * 18.0);
                var s = (float)(body * 0.45 + noise * 0.65);
                mixL[startFrame + i] += s * gainL;
                mixR[startFrame + i] += s * gainR;
            }
        }
        else // Hi-hat / cymbal / percussion
        {
            var isOpen = noteNumber is 46 or 49 or 51 or 52 or 55 or 57;
            var dur = isOpen ? 0.32 : 0.07;
            var decay = isOpen ? 9.0 : 48.0;
            var len = Math.Min(maxLen, (int)(dur * SampleRate));
            var prev = 0.0;
            for (var i = 0; i < len; i++)
            {
                var t = i / (double)SampleRate;
                var n = rng.NextDouble() * 2.0 - 1.0;
                var hp = n - prev * 0.85; // simple high-pass shimmer
                prev = n;
                var s = (float)(hp * Math.Exp(-t * decay) * 0.45);
                mixL[startFrame + i] += s * gainL;
                mixR[startFrame + i] += s * gainR;
            }
        }
    }

    private static List<(long Tick, double StartSec, int UsPerQuarter)> BuildTempoMap(
        List<(long Tick, int UsPerQuarter)> events,
        int ticksPerQuarter)
    {
        var map = new List<(long Tick, double StartSec, int UsPerQuarter)>();
        var currentTick = 0L;
        var currentSec = 0.0;
        var currentTempo = 500000;

        foreach (var (tick, tempo) in events)
        {
            if (tick > currentTick)
            {
                currentSec += (tick - currentTick) * (currentTempo / 1_000_000.0) / ticksPerQuarter;
                currentTick = tick;
            }

            currentTempo = tempo;
            map.Add((currentTick, currentSec, currentTempo));
        }

        return map;
    }

    private static double TickToSeconds(long tick, List<(long Tick, double StartSec, int UsPerQuarter)> map, int ticksPerQuarter)
    {
        var seg = map[0];
        for (var i = 1; i < map.Count; i++)
        {
            if (map[i].Tick <= tick)
            {
                seg = map[i];
            }
            else
            {
                break;
            }
        }

        return seg.StartSec + (tick - seg.Tick) * (seg.UsPerQuarter / 1_000_000.0) / ticksPerQuarter;
    }

    private readonly record struct RenderedNote(
        int Channel,
        int NoteNumber,
        float Velocity,
        int Program,
        float Pan,
        double StartSec,
        double DurationSec);
}
