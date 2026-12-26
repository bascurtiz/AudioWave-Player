# AudioWave Player

Resonic Pro inspired Fast native Windows (.NET 8 / WPF) waveform-first audio player, analyzer, and sample browser.
Based upon: https://github.com/aceton41k/audio-wave-player-dotnet

<img width="70%" alt="AudioWave Player" src="https://github.com/user-attachments/assets/0782a678-d780-4b49-b83d-8d98300a31a4" />

## Unique & Standout Features

- RX-style Waveform ↔ Spectrogram crossfade (`Wave` ↔ `50/50` ↔ `Spec`) with Linear (`0 Hz – Nyquist`) and Logarithmic scales
- Adaptive HD zoomed spectrogram (up to 128× horizontal zoom)
- Interactive Frequency Band Isolation / Band Solo (48 dB/oct Butterworth filter + up to `+36 dB` make-up boost & safety limiter)
- Studio Tempo-Lock pitch shifting powered by Rubber Band v3 (R3 Finer) + optional Formant Preservation & ±50 cents fine tuning
- Synchronized A/B track comparison (`B` / `A↔B`) with Explorer drag & drop onto `A` / `B` and Auto-Normalize (`-14 LUFS`) loudness matching
- Real-time Sound Field stereo visualizer (`Polar Sample`, `Polar Level`, `Lissajous`) with Phase Correlation (`+1 / 0 / -1`) and L/R Balance
- EBU R128 Loudness & True Peak metering (Integrated LUFS, Short-Term LUFS, 4× oversampled `dBTP`)
- Studio Monitoring (`Stereo`, `Mono`, `Mid`, `Side`, `Left`, `Right`, `Swap L/R`, `Dim -12 dB`)
- Multichannel playback (5.1 / 7.1, up to 8 ch) with expanding multichannel VU meters & per-channel Mute/Solo
- Automatic discovery of all standard & custom metadata tags (`SDR`, `Compression`, `BPM`, `Key`, `TXXX`, Vorbis, BWF) as sortable, filterable columns
- Instant WAV slice export, direct WAV slice drag-out, and 1-click multi-slice export from cue markers
- Direct playback of video audio (`MP4, MKV, MOV, WebM, AVI, M4V`), audio inside `ZIP / RAR / 7z` archives, and built-in polyphonic `MIDI` preview
- Silence region highlighting directly on the waveform

## Handy Everyday Features

- Audio Output Device selector (`WASAPI Shared`, `WASAPI Exclusive`, `WaveOut`)
- Fast cold startup (Multicore JIT + ReadyToRun) & glitch-free 1-second asynchronous read-ahead playback buffer
- Wide audio format support via FFmpeg (`WAV, FLAC, MP3, M4A, OGG, OPUS, AAC, AIFF, WMA`)
- Native Windows Explorer 16×16 icons for files, folders, and drives + color-coded format icons & per-user Windows File Associations (no admin required)
- Symmetrical Peak / RMS / Peak-Hold / Clip level meters with live LUFS readout
- Right-click tracklist column chooser, Auto-size (single / all), and persistent column visibility, order & widths
- Recursive subfolder browsing, instant multi-term tag & filename filter (`Ctrl+F`), Favorites / Bookmarks (`FAV`), and Recent Locations
- Cue markers (`M`, `[` / `]`, `1`–`9`) with embedded WAV cue chunk support
- Batch Target folders (Copy / Move / Drag-and-Drop), Recycle Bin delete, Reveal in Explorer, and `Open on YouTube`
- Persisted playback modes (`Play Once`, `Sequential`, `Repeat One`, `Shuffle`) & double-click-to-play workflow
- Dark & Light themes, Windows Taskbar media controls, automatic GitHub release update checker, and built-in Shortcuts overview (`F1`)

## Keyboard & Mouse Shortcuts

| Context | Shortcut | Action |
| :--- | :--- | :--- |
| **Playback & Compare** | `Space` | Play / Pause (auto-loops active selection) |
| | `Enter` / `Double-click` | Load & play track / open `ZIP·RAR·7z` archive |
| | `L` | Toggle loop on active selection |
| | `B` | Switch seamlessly between Compare Slot A ↔ B |
| | `N` | Toggle Auto-Normalize (`-14 LUFS`) |
| | `Alt + M` | Toggle Mono monitoring |
| | `Drag → A / B` | Drop file onto Compare Slot A or B |
| **Waveform & Pitch** | `+` / `-` / `Mouse Wheel` | Horizontal zoom in / out (up to 128×) |
| | `0` | Reset horizontal zoom to 100% |
| | `Shift + Wheel` / `Middle-drag` | Pan zoomed waveform / spectrogram |
| | `Left-drag` / `Right-click` | Select region / clear selection |
| | `Fine Pitch Knob / Wheel` | Fine-tune pitch by ±50 cents (`Shift`: ultra-fine, Double-click/Right-click: reset) |
| **Analyzers & Meters** | `F12` | Cycle: Waveform → Freq: Log → Freq: Lin → Sound Field |
| | `Left-drag` (Freq Analyzer) | Isolate & solo frequency band (48 dB/oct) |
| | `Click` / `Right-click` (Freq Analyzer) | Clear frequency band isolation |
| | `Click VU Top` | Reset peak hold & clip indicators |
| | `5.1 / 7.1 Channel Click` | Mute channel (`Right-click` / `Shift+Click`: Solo) |
| **Markers & Browser** | `M` / `[` `]` / `1`–`9` | Add marker / jump prev-next / jump to marker #1–9 |
| | `Ctrl + F` / `Esc` | Focus / exit tag & filename filter |
| | `Right-click` column header | Choose columns & Auto-size |
| | `F1` | Open / close in-app Shortcuts overview |

## Build & Installer

- End-user self-contained installer (includes .NET 8 runtime, Rubber Band v3, SharpCompress & FFmpeg): `installer/Output/AudioWavePlayer-Setup-1.0.0-win-x64.exe`
- Development requires .NET 8 SDK (`net8.0-windows`) and `ffmpeg.exe` (in `./ffmpeg/ffmpeg.exe` or on `PATH`)

```powershell
dotnet build sourcecode\AudioWave.Player.csproj -c Release
dotnet run --project sourcecode\AudioWave.Player.csproj -c Release
.\installer\build-installer.ps1
```

## License Notes

- `NAudio` — MIT
- `SharpCompress` — MIT
- `TagLibSharp` — LGPL-2.1
- `RubberBandSharp` / `librubberband` — GPL-2.0+ (commercial licenses available from Breakfast Quay)
- `FFmpeg` — depends on the distributed build and enabled codecs
