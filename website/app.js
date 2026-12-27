(() => {
  "use strict";

  // =========================================================================
  // 1. THEME SWITCHER (Synced between website & interactive GUI replica)
  // =========================================================================
  function toggleTheme() {
    const html = document.documentElement;
    const next = html.getAttribute("data-theme") === "dark" ? "light" : "dark";
    html.setAttribute("data-theme", next);
    const guiThemeBtn = document.getElementById("aw-gui-theme");
    if (guiThemeBtn) guiThemeBtn.textContent = next === "dark" ? "☾" : "☀";
    state.specCacheDirty = true;
    drawRotaryKnob();
  }

  // =========================================================================
  // 3. DEMO LIBRARY & STATE FOR INTERACTIVE GUI
  // =========================================================================
  const FORMAT_COLORS = {
    FLAC: "#2E9E47",
    WAV: "#1E88E5",
    MP3: "#E53935",
    M4A: "#FB8C00",
    OGG: "#8E24AA",
    OPUS: "#00897B",
    AAC: "#F4511E",
    AIFF: "#3949AB",
    WMA: "#D81B60"
  };

  const DEMO_TRACKS = [
    {
      id: "t1",
      folder: "acapellas",
      name: "Afrojack - Wish You Were Here (Acapella) (InstVoc-Duo-v2).flac",
      title: "Afrojack - Wish You Were Here (Acapella) (InstVoc-Duo-v2)",
      ext: "FLAC",
      durationSec: 177.147,
      duration: "2:57.147",
      hz: 44100,
      channels: "2 (stereo)",
      bits: "16-bit",
      bitrate: "665 kbps",
      sdr: "27.4",
      compression: "lossless",
      artist: "Afrojack",
      lufsInt: -16.7,
      lufsSt: -13.1,
      truePeak: -1.75,
      seed: 101,
      cutoff: 0.94,
      silences: [[0.0, 0.08], [0.47, 0.495], [0.76, 0.785]]
    },
    {
      id: "t2",
      folder: "acapellas",
      name: "Aitch ft. Tiggs da Author - COL4 BCK (Acapella).flac",
      title: "Aitch ft. Tiggs da Author - COL4 BCK (Acapella)",
      ext: "FLAC",
      durationSec: 145.82,
      duration: "2:25.820",
      hz: 44100,
      channels: "2 (stereo)",
      bits: "16-bit",
      bitrate: "592 kbps",
      sdr: "22.0",
      compression: "lossy",
      artist: "Aitch ft. Tiggs da Author",
      lufsInt: -14.9,
      lufsSt: -11.4,
      truePeak: -0.62,
      seed: 207,
      cutoff: 0.72,
      silences: [[0.0, 0.04], [0.62, 0.65]]
    },
    {
      id: "t3",
      folder: "acapellas",
      name: "Aiden Rdm - Ultimo Beso (Acapella).flac",
      title: "Aiden Rdm - Ultimo Beso (Acapella)",
      ext: "FLAC",
      durationSec: 204.24,
      duration: "3:24.240",
      hz: 48000,
      channels: "2 (stereo)",
      bits: "24-bit",
      bitrate: "918 kbps",
      sdr: "20.9",
      compression: "lossless",
      artist: "Aiden Rdm",
      lufsInt: -15.4,
      lufsSt: -12.0,
      truePeak: -1.12,
      seed: 313,
      cutoff: 0.96,
      silences: [[0.0, 0.05], [0.33, 0.355], [0.91, 1.0]]
    },
    {
      id: "t4",
      folder: "masters",
      name: "SubFocus - Solar System (24-bit Club Master).wav",
      title: "SubFocus - Solar System (24-bit Club Master)",
      ext: "WAV",
      durationSec: 262.9,
      duration: "4:22.900",
      hz: 48000,
      channels: "2 (stereo)",
      bits: "24-bit",
      bitrate: "2304 kbps",
      sdr: "29.3",
      compression: "lossless",
      artist: "SubFocus",
      lufsInt: -8.2,
      lufsSt: -6.4,
      truePeak: -0.18,
      seed: 419,
      cutoff: 0.98,
      silences: [[0.0, 0.015]]
    },
    {
      id: "t5",
      folder: "masters",
      name: "Midnight Tape - Analog Synth Pad (Reference).mp3",
      title: "Midnight Tape - Analog Synth Pad (Reference)",
      ext: "MP3",
      durationSec: 185.2,
      duration: "3:05.200",
      hz: 44100,
      channels: "2 (stereo)",
      bits: "16-bit",
      bitrate: "320 kbps",
      sdr: "24.6",
      compression: "lossy",
      artist: "Midnight Tape",
      lufsInt: -13.8,
      lufsSt: -11.9,
      truePeak: -0.84,
      seed: 521,
      cutoff: 0.78,
      silences: [[0.0, 0.03], [0.88, 0.94]]
    },
    {
      id: "t6",
      folder: "samples",
      name: "Amen_Break_172bpm_Clean_Dry.opus",
      title: "Amen_Break_172bpm_Clean_Dry [Drum Breaks.zip]",
      ext: "OPUS",
      durationSec: 11.16,
      duration: "0:11.160",
      hz: 48000,
      channels: "2 (stereo)",
      bits: "16-bit",
      bitrate: "192 kbps",
      sdr: "28.1",
      compression: "lossy",
      artist: "Archive Sample",
      lufsInt: -11.6,
      lufsSt: -9.8,
      truePeak: -0.35,
      seed: 643,
      cutoff: 0.86,
      silences: []
    }
  ];

  const MONITOR_MODES = [
    "Stereo",
    "Mono",
    "Mid",
    "Side",
    "Left",
    "Right",
    "Swap L/R",
    "Dim -12dB"
  ];

  const ANALYZER_MODES = [
    { id: "wave", label: "Analyzer", badge: "" },
    { id: "freq-log", label: "Freq: Log", badge: "FREQ ANALYZER · LOG (20 Hz – 20 kHz) · Drag to isolate band (48 dB/oct)" },
    { id: "freq-lin", label: "Freq: Lin", badge: "FREQ ANALYZER · LIN (0 Hz – 22 kHz) · Drag to isolate band (48 dB/oct)" },
    { id: "soundfield", label: "Sound Field", badge: "SOUND FIELD · Real-Time Stereo Scope & Phase Correlation" }
  ];

  const state = {
    playing: true,
    progress: 0.702, // ~2:04.424 matching screenshot.png
    slot: "A",
    slotATrackId: "t1",
    slotBTrackId: "t4",
    activeTrackId: "t1",
    folder: "all",
    filterText: "",
    dockTab: "inspect",
    specMix: 0.5,
    linearScale: true,
    showSilence: false,
    zoom: 1,
    viewStart: 0,
    analyzerIndex: 0,
    sfMode: "polar-sample",
    loop: false,
    tempoLock: true,
    pitchSemis: 0,
    fineCents: 0,
    autoNorm: false,
    monitorIndex: 0,
    volume: 80,
    favorites: new Set(["t4"]),
    markers: [
      { pos: 0.235, label: "Verse 1" },
      { pos: 0.578, label: "Chorus Hook" }
    ],
    selection: null, // { start, end } in normalized [0..1]
    bandIso: null, // { f0, f1 } in normalized [0..1]
    peakDbL: -9.0,
    peakDbR: -10.5,
    rmsDbL: -18.0,
    rmsDbR: -19.2,
    holdDbL: -3.2,
    holdDbR: -4.1,
    holdTimerL: 0.9,
    holdTimerR: 0.9,
    maxDbL: -1.8,
    maxDbR: -3.6,
    clipL: false,
    clipR: false,
    liveLufs: -13.3,
    lufsTickAcc: 0,
    specCacheCanvas: null,
    specCacheDirty: true
  };

  function getActiveTrack() {
    return DEMO_TRACKS.find((t) => t.id === state.activeTrackId) || DEMO_TRACKS[0];
  }

  // Deterministic PRNG for realistic, repeatable studio waveforms per track
  function mulberry32(seed) {
    let a = seed >>> 0;
    return () => {
      a |= 0;
      a = (a + 0x6d2b79f5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  const waveformCache = new Map();
  function getWaveformPeaks(track) {
    if (waveformCache.has(track.id)) return waveformCache.get(track.id);
    const count = 900;
    const rng = mulberry32(track.seed);
    const L = new Float32Array(count);
    const R = new Float32Array(count);
    const energy = new Float32Array(count);

    for (let i = 0; i < count; i++) {
      const p = i / count;
      let silent = false;
      for (const [s0, s1] of track.silences) {
        if (p >= s0 && p <= s1) {
          silent = true;
          break;
        }
      }
      if (silent) {
        L[i] = 0.015 + rng() * 0.025;
        R[i] = 0.015 + rng() * 0.025;
        energy[i] = 0.04;
        continue;
      }

      // Musical phrase envelope + rhythmic transients
      const macro =
        0.58 +
        0.22 * Math.sin(p * Math.PI * 6.5 + track.seed) +
        0.16 * Math.sin(p * Math.PI * 19.0) +
        0.08 * Math.cos(p * Math.PI * 43.0);
      const beat = Math.pow(Math.abs(Math.sin(p * Math.PI * 64 + track.seed * 0.3)), 0.45);
      const base = Math.max(0.12, Math.min(0.96, macro * (0.58 + 0.42 * beat)));
      L[i] = Math.min(0.97, base * (0.76 + rng() * 0.3));
      R[i] = Math.min(0.97, base * (0.74 + rng() * 0.3));
      energy[i] = Math.min(1, (L[i] + R[i]) * 0.55);
    }

    const data = { L, R, energy, count };
    waveformCache.set(track.id, data);
    return data;
  }

  // Exact iZotope RX-style thermal LUT from SpectrogramService.cs
  const RX_LUT = (() => {
    const stops = [
      [0.0, 4, 5, 10],
      [0.18, 18, 28, 54],
      [0.36, 72, 42, 26],
      [0.54, 166, 72, 14],
      [0.72, 234, 134, 24],
      [0.88, 252, 214, 86],
      [1.0, 255, 252, 224]
    ];
    const lut = new Uint8ClampedArray(256 * 3);
    for (let i = 0; i < 256; i++) {
      const t = i / 255;
      let s0 = stops[0];
      let s1 = stops[stops.length - 1];
      for (let s = 0; s < stops.length - 1; s++) {
        if (t >= stops[s][0] && t <= stops[s + 1][0]) {
          s0 = stops[s];
          s1 = stops[s + 1];
          break;
        }
      }
      const f = Math.max(0, Math.min(1, (t - s0[0]) / Math.max(0.0001, s1[0] - s0[0])));
      lut[i * 3] = Math.round(s0[1] + (s1[1] - s0[1]) * f);
      lut[i * 3 + 1] = Math.round(s0[2] + (s1[2] - s0[2]) * f);
      lut[i * 3 + 2] = Math.round(s0[3] + (s1[3] - s0[3]) * f);
    }
    return lut;
  })();

  function formatTime(sec) {
    const clamped = Math.max(0, sec);
    const m = Math.floor(clamped / 60);
    const s = Math.floor(clamped % 60);
    const ms = Math.floor((clamped - Math.floor(clamped)) * 1000);
    return `${m}:${String(s).padStart(2, "0")}.${String(ms).padStart(3, "0")}`;
  }

  function formatShortTime(sec) {
    const m = Math.floor(sec / 60);
    const s = Math.floor(sec % 60);
    return `${m}:${String(s).padStart(2, "0")}`;
  }

  // =========================================================================
  // 4. CANVAS RENDERING (Waveform+Spec, Freq Analyzer, Sound Field, VU, Knob)
  // =========================================================================
  const mainCanvas = document.getElementById("aw-main-canvas");
  const mainCtx = mainCanvas.getContext("2d");
  const vuCanvas = document.getElementById("aw-vu-canvas");
  const vuCtx = vuCanvas.getContext("2d");
  const knobCanvas = document.getElementById("aw-knob-canvas");
  const knobCtx = knobCanvas.getContext("2d");

  function rebuildSpectrogramOffscreen(width, height) {
    const track = getActiveTrack();
    const peaks = getWaveformPeaks(track);
    const off = document.createElement("canvas");
    const w = Math.max(240, Math.min(640, Math.floor(width / 2)));
    const h = Math.max(120, Math.min(240, Math.floor(height / 2)));
    off.width = w;
    off.height = h;
    const ctx = off.getContext("2d");
    const img = ctx.createImageData(w, h);
    const data = img.data;
    const viewSpan = 1 / state.zoom;
    const chH = Math.floor((h - 2) / 2);

    for (let x = 0; x < w; x++) {
      const p = state.viewStart + (x / w) * viewSpan;
      const idx = Math.min(peaks.count - 1, Math.max(0, Math.floor(p * peaks.count)));
      const e = peaks.energy[idx];

      for (let ch = 0; ch < 2; ch++) {
        const yBase = ch === 0 ? 0 : chH + 2;
        for (let row = 0; row < chH; row++) {
          const yNorm = 1 - row / Math.max(1, chH - 1); // 0 = bottom (0 Hz), 1 = top (Nyquist)
          const freqAxis = state.linearScale ? yNorm : Math.pow(yNorm, 0.52);

          // Harmonic overtone ridges + realistic HF rolloff at track.cutoff
          const cutoffMask =
            freqAxis < track.cutoff
              ? 1 - 0.55 * Math.pow(freqAxis / track.cutoff, 1.35)
              : Math.max(0, 1 - (freqAxis - track.cutoff) * 14);
          const harmonic =
            0.78 +
            0.22 * Math.sin(freqAxis * 28 + p * 34 + ch * 1.4) +
            0.14 * Math.cos(freqAxis * 62 - p * 21);
          const noise = (((x * 37 + row * 17 + ch * 13 + track.seed) % 97) / 97 - 0.5) * 0.14;
          const intensity = Math.max(
            0,
            Math.min(1, (e * cutoffMask * harmonic + noise) * (e < 0.08 ? 0.15 : 0.92))
          );

          const lutIdx = Math.min(255, Math.max(0, Math.floor(intensity * 255))) * 3;
          const px = ((yBase + row) * w + x) * 4;
          data[px] = RX_LUT[lutIdx];
          data[px + 1] = RX_LUT[lutIdx + 1];
          data[px + 2] = RX_LUT[lutIdx + 2];
          data[px + 3] = 255;
        }
      }
    }

    ctx.putImageData(img, 0, 0);
    state.specCacheCanvas = off;
    state.specCacheDirty = false;
  }

  function renderWaveformView(w, h) {
    const isDark = document.documentElement.getAttribute("data-theme") !== "light";
    const track = getActiveTrack();
    const peaks = getWaveformPeaks(track);
    const rulerH = 22;
    const plotY = rulerH;
    const plotH = h - rulerH;
    const chH = (plotH - 2) / 2;
    const viewSpan = 1 / state.zoom;
    const viewEnd = Math.min(1, state.viewStart + viewSpan);

    // Background (exact WaveformControl.cs _darkBackground / _lightBackground)
    mainCtx.fillStyle = isDark ? "#121418" : "#F6F7F9";
    mainCtx.fillRect(0, 0, w, h);

    // Ruler bar (exact WaveformControl.cs _darkRulerBg / _lightRulerBg)
    mainCtx.fillStyle = isDark ? "#1D2026" : "#EAEEF3";
    mainCtx.fillRect(0, 0, w, rulerH);
    mainCtx.strokeStyle = isDark ? "#2E333E" : "#C8D1DC";
    mainCtx.beginPath();
    mainCtx.moveTo(0, rulerH - 0.5);
    mainCtx.lineTo(w, rulerH - 0.5);
    mainCtx.stroke();

    // Ruler ticks
    mainCtx.fillStyle = isDark ? "#8A96A6" : "#606C7A";
    mainCtx.font = "10px 'JetBrains Mono', monospace";
    const tickCount = Math.max(5, Math.min(12, Math.floor(w / 85)));
    for (let i = 0; i <= tickCount; i++) {
      const frac = i / tickCount;
      const x = Math.round(frac * w);
      const sec = (state.viewStart + frac * viewSpan) * track.durationSec;
      mainCtx.fillText(formatShortTime(sec), x + 4, 14);
      mainCtx.strokeStyle = isDark ? "rgba(255,255,255,0.08)" : "rgba(0,0,0,0.08)";
      mainCtx.beginPath();
      mainCtx.moveTo(x + 0.5, rulerH - 5);
      mainCtx.lineTo(x + 0.5, rulerH);
      mainCtx.stroke();
    }

    // Exact WaveformControl.cs blend & opacity curves for Dark & Light themes
    const blend = Math.max(0, Math.min(1, state.specMix));
    const hasSpec = blend > 0.001;
    const specOpacity = hasSpec
      ? isDark
        ? Math.min(1, blend * 1.25)
        : Math.min(1, Math.pow(blend, 0.55) * 1.15)
      : 0;
    const useLightWaveOverSpec = hasSpec && !isDark && specOpacity >= 0.45;

    // 1. Spectrogram layer
    if (hasSpec) {
      if (state.specCacheDirty || !state.specCacheCanvas) {
        rebuildSpectrogramOffscreen(w, plotH);
      }
      mainCtx.save();
      mainCtx.globalAlpha = specOpacity;
      mainCtx.imageSmoothingEnabled = true;
      mainCtx.drawImage(state.specCacheCanvas, 0, plotY, w, plotH);
      mainCtx.restore();
    }

    // Silence highlighting (exact WaveformControl.cs blue silence tint + #3C68A0 top indicator bar)
    if (state.showSilence && track.silences.length) {
      for (const [s0, s1] of track.silences) {
        if (s1 < state.viewStart || s0 > viewEnd) continue;
        const x0 = ((Math.max(s0, state.viewStart) - state.viewStart) / viewSpan) * w;
        const x1 = ((Math.min(s1, viewEnd) - state.viewStart) / viewSpan) * w;
        const sw = Math.max(2, x1 - x0);
        mainCtx.fillStyle = isDark || useLightWaveOverSpec
          ? "rgba(16, 36, 68, 0.28)"
          : "rgba(60, 104, 160, 0.165)";
        mainCtx.fillRect(x0, plotY, sw, plotH);
        mainCtx.fillStyle = "#3C68A0";
        mainCtx.fillRect(x0, plotY, sw, 2);
      }
    }

    // Channel divider
    mainCtx.fillStyle = isDark || useLightWaveOverSpec ? "#232833" : "#DCE0E6";
    mainCtx.fillRect(0, plotY + chH, w, 2);

    // 2. Waveform layer (exact WaveformControl.cs colors & opacity)
    if (blend < 0.999) {
      const waveOpacity = hasSpec ? Math.min(1, (1 - blend) * 1.45) : 1.0;
      let baseWaveColor;
      let playedWaveColor;
      if (isDark) {
        baseWaveColor = "#7890A8";
        playedWaveColor = "#CEE5FA";
      } else if (useLightWaveOverSpec) {
        // High-contrast light off-white waveform over dark spectrogram backdrop (matches light-theme GUI!)
        baseWaveColor = "#B2C0D0";
        playedWaveColor = "#F5F9FD";
      } else if (hasSpec) {
        baseWaveColor = "#445262";
        playedWaveColor = "#202E40";
      } else {
        baseWaveColor = "#5F6D7D";
        playedWaveColor = "#3C4C5E";
      }

      mainCtx.save();
      mainCtx.globalAlpha = waveOpacity;
      const playX = ((state.progress - state.viewStart) / viewSpan) * w;

      for (let ch = 0; ch < 2; ch++) {
        const arr = ch === 0 ? peaks.L : peaks.R;
        const midY = plotY + (ch === 0 ? chH * 0.5 : chH + 2 + chH * 0.5);
        const ampScale = chH * 0.44;

        // Centerline
        mainCtx.strokeStyle = isDark || useLightWaveOverSpec
          ? "rgba(180, 205, 230, 0.22)"
          : "rgba(60, 76, 94, 0.22)";
        mainCtx.beginPath();
        mainCtx.moveTo(0, midY);
        mainCtx.lineTo(w, midY);
        mainCtx.stroke();

        const step = Math.max(1, Math.floor(w / 520));
        for (let x = 0; x < w; x += step) {
          const p = state.viewStart + (x / w) * viewSpan;
          const idx = Math.min(peaks.count - 1, Math.max(0, Math.floor(p * peaks.count)));
          const barH = Math.max(1, arr[idx] * ampScale);
          mainCtx.fillStyle = x <= playX ? playedWaveColor : baseWaveColor;
          mainCtx.fillRect(x, midY - barH, step, barH * 2);
        }
      }
      mainCtx.restore();
    }

    // 3. Frequency scale labels on right (exact WaveformControl.cs _freqLabelBg & _freqLabelText)
    if (hasSpec && blend >= 0.15) {
      const labels = state.linearScale ? ["22k", "15k", "10k", "5k", "0"] : ["20k", "6k", "2k", "500", "20"];
      mainCtx.font = "9.5px 'JetBrains Mono', monospace";
      mainCtx.textAlign = "right";
      for (let ch = 0; ch < 2; ch++) {
        const top = plotY + (ch === 0 ? 11 : chH + 13);
        const span = chH - 16;
        labels.forEach((lbl, idx) => {
          const y = top + (idx / (labels.length - 1)) * span;
          const tw = mainCtx.measureText(lbl).width;
          mainCtx.fillStyle = "rgba(10, 12, 16, 0.59)";
          mainCtx.fillRect(w - tw - 9, y - 8.5, tw + 6, 11);
          mainCtx.fillStyle = "#DAE2EC";
          mainCtx.fillText(lbl, w - 6, y);
        });
      }
      mainCtx.textAlign = "left";
    }

    // Loop selection region (exact WaveformControl.cs style: subtle rgba(208,224,120,0.204) fill + 1px vertical edge lines)
    if (state.selection) {
      const s0 = Math.min(state.selection.start, state.selection.end);
      const s1 = Math.max(state.selection.start, state.selection.end);
      if (s1 > state.viewStart && s0 < viewEnd) {
        const clamped0 = Math.max(s0, state.viewStart);
        const clamped1 = Math.min(s1, viewEnd);
        const x0 = Math.round(((clamped0 - state.viewStart) / viewSpan) * w);
        const x1 = Math.round(((clamped1 - state.viewStart) / viewSpan) * w);

        mainCtx.fillStyle = "rgba(208, 224, 120, 0.204)";
        mainCtx.fillRect(x0, plotY, Math.max(1, x1 - x0), plotH);

        mainCtx.strokeStyle = isDark ? "#D0E078" : "#FF7A3D";
        mainCtx.lineWidth = 1;
        if (s0 >= state.viewStart && s0 <= viewEnd) {
          mainCtx.beginPath();
          mainCtx.moveTo(x0 + 0.5, plotY);
          mainCtx.lineTo(x0 + 0.5, plotY + plotH);
          mainCtx.stroke();
        }
        if (s1 >= state.viewStart && s1 <= viewEnd) {
          mainCtx.beginPath();
          mainCtx.moveTo(x1 - 0.5, plotY);
          mainCtx.lineTo(x1 - 0.5, plotY + plotH);
          mainCtx.stroke();
        }
      }
    }

    // Cue markers (matching WaveformControl.cs _darkMarkerBrush #D0E078 / _lightMarkerBrush #44762A)
    const markerColor = isDark ? "#D0E078" : "#44762A";
    state.markers.forEach((mk, idx) => {
      if (mk.pos < state.viewStart || mk.pos > viewEnd) return;
      const mx = Math.round(((mk.pos - state.viewStart) / viewSpan) * w) + 0.5;
      mainCtx.strokeStyle = isDark ? "rgba(208, 224, 120, 0.78)" : "rgba(68, 118, 42, 0.78)";
      mainCtx.setLineDash([3, 3]);
      mainCtx.beginPath();
      mainCtx.moveTo(mx, plotY);
      mainCtx.lineTo(mx, h);
      mainCtx.stroke();
      mainCtx.setLineDash([]);

      mainCtx.fillStyle = markerColor;
      mainCtx.fillRect(mx, plotY + 2, 16, 13);
      mainCtx.fillStyle = isDark ? "#12161A" : "#FFFFFF";
      mainCtx.font = "bold 9px 'JetBrains Mono', monospace";
      mainCtx.fillText(String(idx + 1), mx + 5, plotY + 11.5);
    });

    // Playhead + orange timestamp pill (faithful to screenshot.png)
    if (state.progress >= state.viewStart && state.progress <= viewEnd) {
      const px = Math.round(((state.progress - state.viewStart) / viewSpan) * w) + 0.5;
      mainCtx.strokeStyle = "#FF7A3D";
      mainCtx.lineWidth = 1.6;
      mainCtx.beginPath();
      mainCtx.moveTo(px, plotY);
      mainCtx.lineTo(px, h);
      mainCtx.stroke();
      mainCtx.lineWidth = 1;

      const label = formatTime(state.progress * track.durationSec);
      const pillW = 62;
      const pillH = 19;
      const pillX = Math.max(4, Math.min(w - pillW - 4, px - pillW / 2));
      const pillY = h - pillH - 6;
      mainCtx.fillStyle = "#FF7A3D";
      mainCtx.fillRect(pillX, pillY, pillW, pillH);
      mainCtx.fillStyle = "#14171C";
      mainCtx.font = "bold 10.5px 'JetBrains Mono', monospace";
      mainCtx.textAlign = "center";
      mainCtx.fillText(label, pillX + pillW / 2, pillY + 13);
      mainCtx.textAlign = "left";
    }
  }

  function renderFreqAnalyzerView(w, h, nowMs, isLog) {
    const isDark = document.documentElement.getAttribute("data-theme") !== "light";
    const track = getActiveTrack();
    mainCtx.fillStyle = isDark ? "#1A1D24" : "#E8EDF3";
    mainCtx.fillRect(0, 0, w, h);

    // Grid lines
    mainCtx.strokeStyle = isDark ? "rgba(255,255,255,0.06)" : "rgba(0,0,0,0.07)";
    mainCtx.font = "10px 'JetBrains Mono', monospace";
    mainCtx.fillStyle = isDark ? "#7F8E9F" : "#5A6676";

    const dbLines = [0, -12, -24, -36, -48, -60, -72];
    dbLines.forEach((db, idx) => {
      const y = 26 + (idx / (dbLines.length - 1)) * (h - 48);
      mainCtx.beginPath();
      mainCtx.moveTo(0, Math.round(y) + 0.5);
      mainCtx.lineTo(w, Math.round(y) + 0.5);
      mainCtx.stroke();
      mainCtx.fillText(`${db} dB`, 8, y - 3);
    });

    const freqLabels = isLog
      ? ["30", "60", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"]
      : ["2k", "4k", "6k", "8k", "10k", "12k", "14k", "16k", "18k", "20k"];
    freqLabels.forEach((lbl, idx) => {
      const x = ((idx + 0.6) / (freqLabels.length + 0.4)) * w;
      mainCtx.beginPath();
      mainCtx.moveTo(Math.round(x) + 0.5, 22);
      mainCtx.lineTo(Math.round(x) + 0.5, h - 20);
      mainCtx.stroke();
      mainCtx.fillText(lbl, x - 10, h - 6);
    });

    // Animated FFT curve matching FrequencyAnalyzerControl.cs (#8EA0B6 stroke + steel gradient)
    const t = nowMs * 0.004 * (state.playing ? 1 : 0.05);
    const bins = 128;
    mainCtx.beginPath();
    for (let i = 0; i <= bins; i++) {
      const u = i / bins;
      const x = u * w;
      const shape = isLog
        ? Math.exp(-Math.pow((u - 0.24) * 3.1, 2)) * 0.62 +
          Math.exp(-Math.pow((u - 0.54) * 4.2, 2)) * 0.45 +
          Math.exp(-Math.pow((u - 0.78) * 5.0, 2)) * 0.26
        : Math.max(0.04, (1 - u * 0.85) * (u < track.cutoff ? 0.72 : 0.14));
      const motion =
        0.11 * Math.sin(u * 22 + t * 1.9 + track.seed) +
        0.07 * Math.cos(u * 47 - t * 2.7) +
        0.05 * Math.sin(u * 91 + t * 3.8);
      const amp = Math.max(0.03, Math.min(0.94, shape + motion * (state.playing ? 1 : 0.2)));
      const y = h - 22 - amp * (h - 52);
      if (i === 0) mainCtx.moveTo(x, y);
      else mainCtx.lineTo(x, y);
    }

    const fillGrad = mainCtx.createLinearGradient(0, 24, 0, h - 20);
    fillGrad.addColorStop(0, "rgba(134, 152, 174, 0.82)");
    fillGrad.addColorStop(0.5, "rgba(112, 128, 149, 0.65)");
    fillGrad.addColorStop(1, "rgba(92, 106, 126, 0.35)");

    mainCtx.strokeStyle = "#8EA0B6";
    mainCtx.lineWidth = 2;
    mainCtx.stroke();
    mainCtx.lineTo(w, h - 20);
    mainCtx.lineTo(0, h - 20);
    mainCtx.closePath();
    mainCtx.fillStyle = fillGrad;
    mainCtx.fill();
    mainCtx.lineWidth = 1;

    // Interactive Frequency Band Isolation overlay (exact FrequencyAnalyzerControl.cs style)
    if (state.bandIso) {
      const f0 = Math.min(state.bandIso.f0, state.bandIso.f1);
      const f1 = Math.max(state.bandIso.f0, state.bandIso.f1);
      const x0 = Math.round(f0 * w);
      const x1 = Math.round(f1 * w);

      // Dim outside regions
      mainCtx.fillStyle = isDark ? "rgba(10, 12, 17, 0.55)" : "rgba(226, 232, 240, 0.45)";
      if (x0 > 0) mainCtx.fillRect(0, 0, x0, h);
      if (x1 < w) mainCtx.fillRect(x1, 0, w - x1, h);

      // Subtle lime-olive band fill + crisp 1.5px vertical edge lines (no top/bottom box border)
      mainCtx.fillStyle = "rgba(208, 224, 120, 0.173)";
      mainCtx.fillRect(x0, 0, Math.max(1, x1 - x0), h);

      mainCtx.strokeStyle = "#D0E078";
      mainCtx.lineWidth = 1.5;
      mainCtx.beginPath();
      mainCtx.moveTo(x0 + 0.5, 0);
      mainCtx.lineTo(x0 + 0.5, h);
      mainCtx.moveTo(x1 - 0.5, 0);
      mainCtx.lineTo(x1 - 0.5, h);
      mainCtx.stroke();
      mainCtx.lineWidth = 1;

      const toHz = (u) =>
        isLog ? Math.round(24 * Math.pow(22050 / 24, u)) : Math.round(u * 22050);
      const fmtHz = (hz) => (hz >= 1000 ? `${(hz / 1000).toFixed(2)} kHz` : `${hz} Hz`);
      const tag = `${fmtHz(toHz(f0))} – ${fmtHz(toHz(f1))}`;

      mainCtx.font = "10.5px 'JetBrains Mono', monospace";
      const pillW = Math.ceil(mainCtx.measureText(tag).width + 14);
      const pillH = 20;
      const pillX = Math.max(4, Math.min(w - pillW - 4, (x0 + x1 - pillW) / 2));
      const pillY = 28;

      mainCtx.fillStyle = "#D0E078";
      mainCtx.beginPath();
      if (mainCtx.roundRect) {
        mainCtx.roundRect(pillX, pillY, pillW, pillH, 2.5);
      } else {
        mainCtx.rect(pillX, pillY, pillW, pillH);
      }
      mainCtx.fill();

      mainCtx.fillStyle = "#12161A";
      mainCtx.fillText(tag, pillX + 7, pillY + 13.5);
    }
  }

  function renderSoundFieldView(w, h, nowMs) {
    const isDark = document.documentElement.getAttribute("data-theme") !== "light";
    mainCtx.fillStyle = isDark ? "#13161B" : "#EFF2F6";
    mainCtx.fillRect(0, 0, w, h);

    const cx = w * 0.5;
    const cy = h * 0.62;
    const rad = Math.min(w * 0.34, h * 0.54);
    const t = nowMs * 0.0025 * (state.playing ? 1 : 0.05);

    // Polar rings & axes
    mainCtx.strokeStyle = isDark ? "rgba(152,164,179,0.18)" : "rgba(24,32,42,0.16)";
    [0.33, 0.66, 1.0].forEach((r) => {
      mainCtx.beginPath();
      if (state.sfMode === "lissajous") {
        mainCtx.arc(cx, h * 0.5, rad * 0.85 * r, 0, Math.PI * 2);
      } else {
        mainCtx.arc(cx, cy, rad * r, Math.PI, 0);
      }
      mainCtx.stroke();
    });

    // L / M / R guide rays
    const originY = state.sfMode === "lissajous" ? h * 0.5 : cy;
    [-45, 0, 45].forEach((deg) => {
      const a = ((deg - 90) * Math.PI) / 180;
      mainCtx.beginPath();
      mainCtx.moveTo(cx, originY);
      mainCtx.lineTo(cx + Math.cos(a) * rad, originY + Math.sin(a) * rad);
      mainCtx.stroke();
    });

    // Stereo vector cloud
    mainCtx.strokeStyle = "#FF7A3D";
    mainCtx.fillStyle = "rgba(255, 122, 61, 0.24)";
    mainCtx.lineWidth = 1.5;
    mainCtx.beginPath();
    const pts = 96;
    for (let i = 0; i <= pts; i++) {
      const p = i / pts;
      const l = Math.sin(p * Math.PI * 6 + t * 2.1) * 0.6 + Math.sin(p * Math.PI * 15 - t * 3.4) * 0.35;
      const r = Math.sin(p * Math.PI * 6 + t * 2.1 + 0.42) * 0.6 + Math.cos(p * Math.PI * 13 + t * 2.8) * 0.35;
      const mid = (l + r) * 0.5;
      const side = (l - r) * 0.5;

      let px, py;
      if (state.sfMode === "lissajous") {
        px = cx + side * rad * 1.15;
        py = h * 0.5 - mid * rad * 0.92;
      } else if (state.sfMode === "polar-level") {
        const ang = Math.PI + p * Math.PI;
        const mag = (0.35 + 0.55 * Math.abs(Math.sin(p * Math.PI * 3 + t)) * Math.sin(p * Math.PI)) * rad;
        px = cx + Math.cos(ang) * mag;
        py = cy + Math.sin(ang) * mag;
      } else {
        px = cx + side * rad * 1.25;
        py = cy - Math.abs(mid) * rad * 0.95;
      }
      if (i === 0) mainCtx.moveTo(px, py);
      else mainCtx.lineTo(px, py);
    }
    mainCtx.stroke();
    if (state.sfMode === "polar-level") mainCtx.fill();
    mainCtx.lineWidth = 1;

    // Phase Correlation bar (+1 / 0 / -1) at bottom
    const barW = Math.min(340, w - 60);
    const barX = (w - barW) / 2;
    const barY = h - 26;
    mainCtx.fillStyle = isDark ? "#262A32" : "#DCE2EA";
    mainCtx.fillRect(barX, barY, barW, 8);
    const corr = 0.78 + 0.12 * Math.sin(t * 1.4);
    const corrX = barX + ((corr + 1) / 2) * barW;
    mainCtx.fillStyle = "#FF7A3D";
    mainCtx.fillRect(barX + barW / 2, barY, corrX - (barX + barW / 2), 8);

    mainCtx.fillStyle = isDark ? "#98A4B3" : "#5A6676";
    mainCtx.font = "10px 'JetBrains Mono', monospace";
    mainCtx.fillText("-1", barX - 18, barY + 8);
    mainCtx.fillText("0", barX + barW / 2 - 3, barY - 4);
    mainCtx.fillText("+1", barX + barW + 6, barY + 8);
    mainCtx.fillText(`PHASE +${corr.toFixed(2)}`, barX, barY - 4);
  }

  const VU_FLOOR_DB = -60.0;
  function dbToNorm(db) {
    return Math.max(0, Math.min(1, (db - VU_FLOOR_DB) / Math.abs(VU_FLOOR_DB)));
  }

  function resetVuLatches() {
    state.holdDbL = state.peakDbL;
    state.holdDbR = state.peakDbR;
    state.holdTimerL = 0;
    state.holdTimerR = 0;
    state.maxDbL = state.peakDbL;
    state.maxDbR = state.peakDbR;
    state.clipL = false;
    state.clipR = false;
  }

  function renderVuMeter(nowMs, dt) {
    const dpr = window.devicePixelRatio || 1;
    const rect = vuCanvas.getBoundingClientRect();
    if (rect.width < 10 || rect.height < 10) return;
    if (vuCanvas.width !== Math.round(rect.width * dpr) || vuCanvas.height !== Math.round(rect.height * dpr)) {
      vuCanvas.width = Math.round(rect.width * dpr);
      vuCanvas.height = Math.round(rect.height * dpr);
    }

    const w = rect.width;
    const h = rect.height;
    vuCtx.setTransform(dpr, 0, 0, dpr, 0, 0);

    const isDark = document.documentElement.getAttribute("data-theme") !== "light";
    vuCtx.fillStyle = isDark ? "#121418" : "#E6EAF0";
    vuCtx.fillRect(0, 0, w, h);

    // Compute realistic musical Peak & RMS targets in dB (fast transient spikes, genuine crest factor)
    const track = getActiveTrack();
    const peaks = getWaveformPeaks(track);
    const idx = Math.min(peaks.count - 1, Math.floor(state.progress * peaks.count));
    const ampL = peaks.L[idx];
    const ampR = peaks.R[idx];
    const isSilent = ampL < 0.045 && ampR < 0.045;

    let instPeakL = VU_FLOOR_DB;
    let instPeakR = VU_FLOOR_DB;
    let instRmsL = VU_FLOOR_DB;
    let instRmsR = VU_FLOOR_DB;

    if (state.playing && !isSilent && state.volume > 0) {
      const tSec = nowMs * 0.001;
      // Musical rhythm: 128 BPM (or 172 BPM for DnB/Break tracks) with sharp attack & steep decay between beats
      const bpm = track.id === "t4" || track.id === "t6" ? 172 : 126;
      const beatPhase = (tSec * (bpm / 60)) % 1;
      const halfPhase = (tSec * (bpm / 120) + 0.37) % 1;
      const subPhase = (tSec * (bpm / 30) + 0.19) % 1;

      // Sharp percussive transient envelopes (punchy spikes + dips between hits, like Resonic Pro)
      const kickEnv = Math.exp(-beatPhase * 6.5);
      const snareEnv = Math.exp(-halfPhase * 8.0);
      const hatEnv = Math.exp(-subPhase * 11.0);

      // Independent L/R stereo shimmer & transient decorrelation
      const stereoL =
        0.58 * kickEnv +
        0.32 * snareEnv * (0.65 + 0.35 * Math.sin(tSec * 5.3 + track.seed)) +
        0.24 * hatEnv * (0.5 + 0.5 * Math.sin(tSec * 19.7 + 0.4)) +
        0.16 * (0.5 + 0.5 * Math.sin(tSec * 31.1 + track.seed * 0.7));
      const stereoR =
        0.55 * kickEnv +
        0.35 * snareEnv * (0.65 + 0.35 * Math.cos(tSec * 4.9 + track.seed)) +
        0.26 * hatEnv * (0.5 + 0.5 * Math.cos(tSec * 21.3 + 1.1)) +
        0.16 * (0.5 + 0.5 * Math.cos(tSec * 29.4 + track.seed * 1.3));

      // Phrase-level loudness modulation + volume / auto-norm / monitor DSP offsets
      const volDb = 20 * Math.log10(Math.max(0.001, state.volume / 100));
      const normDb = state.autoNorm ? Math.max(-10, Math.min(8, -14.0 - track.lufsInt)) : 0;
      const monitorMode = MONITOR_MODES[state.monitorIndex];
      const dimDb = monitorMode === "Dim -12dB" ? -12.0 : 0.0;

      const envDbL = 20 * Math.log10(Math.max(0.02, ampL));
      const envDbR = 20 * Math.log10(Math.max(0.02, ampR));

      // Peak rides up near track truePeak on hot transients and dips 16-22 dB between hits
      const dynamicSwingL = -18.5 + Math.min(1.12, stereoL) * 21.5;
      const dynamicSwingR = -18.5 + Math.min(1.12, stereoR) * 21.5;

      instPeakL = track.truePeak + envDbL * 0.28 + dynamicSwingL + volDb + normDb + dimDb;
      instPeakR = track.truePeak + envDbR * 0.28 + dynamicSwingR + volDb + normDb + dimDb;

      // Apply Studio Monitor routing to meter channels
      if (monitorMode === "Mono" || monitorMode === "Mid") {
        const avg = (instPeakL + instPeakR) * 0.5;
        instPeakL = avg;
        instPeakR = avg;
      } else if (monitorMode === "Side") {
        const diff = Math.abs(instPeakL - instPeakR) * 0.7;
        instPeakL = Math.max(VU_FLOOR_DB, ((instPeakL + instPeakR) * 0.5) - 7.5 + diff);
        instPeakR = instPeakL;
      } else if (monitorMode === "Left") {
        instPeakR = VU_FLOOR_DB;
      } else if (monitorMode === "Right") {
        instPeakL = VU_FLOOR_DB;
      } else if (monitorMode === "Swap L/R") {
        const tmp = instPeakL;
        instPeakL = instPeakR;
        instPeakR = tmp;
      }

      instPeakL = Math.max(VU_FLOOR_DB, Math.min(0.4, instPeakL));
      instPeakR = Math.max(VU_FLOOR_DB, Math.min(0.4, instPeakR));

      // True musical crest factor: RMS sits 7–13 dB below Peak (wider on sharp transients!)
      const crestL = 7.2 + kickEnv * 4.8 + snareEnv * 2.4;
      const crestR = 7.5 + kickEnv * 4.5 + hatEnv * 2.5;
      instRmsL = Math.max(VU_FLOOR_DB, instPeakL - crestL);
      instRmsR = Math.max(VU_FLOOR_DB, instPeakR - crestR);
    }

    // Studio Meter Ballistics:
    // - Peak: near-instant attack, ~28 dB/s gravity release
    // - RMS: 300ms-style smooth integration (slower attack & release inside the peak bar)
    // - Peak Hold: pins at highest transient for ~1.05s, then drops cleanly at ~24 dB/s
    const updateChannel = (peakKey, rmsKey, holdKey, timerKey, maxKey, clipKey, targetPeak, targetRms) => {
      if (targetPeak >= state[peakKey]) {
        state[peakKey] = state[peakKey] + (targetPeak - state[peakKey]) * Math.min(1, dt * 42);
      } else {
        state[peakKey] = Math.max(VU_FLOOR_DB, state[peakKey] - 28.0 * dt);
      }

      const rmsRate = targetRms > state[rmsKey] ? 11.0 : 6.5;
      state[rmsKey] += (targetRms - state[rmsKey]) * Math.min(1, dt * rmsRate);
      if (state[rmsKey] > state[peakKey] - 1.5) {
        state[rmsKey] = Math.max(VU_FLOOR_DB, state[peakKey] - 1.5);
      }

      if (state[peakKey] >= state[holdKey] - 0.05) {
        state[holdKey] = state[peakKey];
        state[timerKey] = 1.05;
      } else if (state[timerKey] > 0) {
        state[timerKey] = Math.max(0, state[timerKey] - dt);
      } else {
        state[holdKey] = Math.max(state[peakKey], state[holdKey] - 24.0 * dt);
      }

      if (state[peakKey] > state[maxKey]) {
        state[maxKey] = state[peakKey];
      }
      if (state[peakKey] >= -0.05) {
        state[clipKey] = true;
        state[maxKey] = 0.0;
      }
    };

    updateChannel("peakDbL", "rmsDbL", "holdDbL", "holdTimerL", "maxDbL", "clipL", instPeakL, instRmsL);
    updateChannel("peakDbR", "rmsDbR", "holdDbR", "holdTimerR", "maxDbR", "clipR", instPeakR, instRmsR);

    // Live short-term LUFS readout synced to RMS dynamics
    const avgRms = (state.rmsDbL + state.rmsDbR) * 0.5;
    const targetLufs = state.playing && !isSilent
      ? (state.autoNorm ? -14.0 : track.lufsSt) + Math.max(-4.5, Math.min(2.5, (avgRms + 16) * 0.25))
      : VU_FLOOR_DB;
    state.liveLufs += (targetLufs - state.liveLufs) * Math.min(1, dt * 2.8);
    state.lufsTickAcc += dt;
    if (state.lufsTickAcc >= 0.14) {
      state.lufsTickAcc = 0;
      const lufsEl = document.getElementById("aw-lufs-live");
      if (lufsEl) {
        lufsEl.textContent = state.liveLufs <= -55 ? "-∞ LUFS" : `${state.liveLufs.toFixed(1)} LUFS`;
      }
    }

    // Geometry matching LevelMeterControl.cs (Header cell + 1px divider + Meter body + Channel label)
    const headerH = 18;
    const meterTop = headerH + 1;
    const botPad = 15;
    const meterH = Math.max(24, h - meterTop - botPad);
    const centerScaleW = 20;
    const colW = Math.max(14, Math.floor((w - centerScaleW - 4) / 2));
    const leftX = 2;
    const rightX = Math.max(colW + 12, w - colW - 2);

    // Fixed full-height Resonic Pro RMS gradient (clipped per-bar so loud = green, quiet = slate/teal)
    const rmsGrad = vuCtx.createLinearGradient(0, meterTop, 0, meterTop + meterH);
    rmsGrad.addColorStop(0.0, "#58CE66");
    rmsGrad.addColorStop(0.24, "#4EB266");
    rmsGrad.addColorStop(0.5, "#467E6C");
    rmsGrad.addColorStop(0.78, "#405863");
    rmsGrad.addColorStop(1.0, "#384956");

    const drawChannel = (x, rmsDb, peakDb, holdDb, maxDb, clipped, label) => {
      // Top numeric peak-hold header cell (flashes Resonic clip red #E5484D when >= 0.0 dB)
      vuCtx.fillStyle = clipped ? "#E5484D" : isDark ? "#16191E" : "#DCE2EA";
      vuCtx.fillRect(x, 0, colW, headerH);

      const readout =
        maxDb <= VU_FLOOR_DB + 0.5
          ? "-∞"
          : maxDb >= -0.05
          ? "0.0"
          : maxDb.toFixed(1);
      vuCtx.font = "8.8px 'JetBrains Mono', monospace";
      vuCtx.fillStyle = clipped ? "#FFFFFF" : isDark ? "#9BB4D2" : "#243040";
      vuCtx.textAlign = "center";
      vuCtx.fillText(readout, x + colW / 2, 12.5);

      // 1px header divider
      vuCtx.fillStyle = isDark ? "#22262E" : "#C4CCD6";
      vuCtx.fillRect(x, headerH, colW, 1);

      // Meter track background
      vuCtx.fillStyle = isDark ? "#121418" : "#E6EAF0";
      vuCtx.fillRect(x, meterTop, colW, meterH);

      // Outer Peak bar + crisp 1px bright top rim (#4E647C)
      const peakNorm = dbToNorm(peakDb);
      if (peakNorm > 0.004) {
        const pH = Math.round(meterH * peakNorm);
        const pY = meterTop + meterH - pH;
        vuCtx.fillStyle = isDark ? "#344252" : "#8EA2B8";
        vuCtx.fillRect(x, pY, colW, pH);
        vuCtx.fillStyle = isDark ? "#4E647C" : "#6A829C";
        vuCtx.fillRect(x, pY, colW, 1);
      }

      // Centered inner RMS bar clipped against the full-height Resonic green→teal gradient
      const rmsNorm = dbToNorm(rmsDb);
      if (rmsNorm > 0.004) {
        const rH = Math.round(meterH * rmsNorm);
        const rY = meterTop + meterH - rH;
        const inset = Math.max(2, Math.round(colW * 0.22));
        const rmsW = Math.max(3, colW - inset * 2);

        vuCtx.save();
        vuCtx.beginPath();
        vuCtx.rect(x + inset, rY, rmsW, rH);
        vuCtx.clip();
        vuCtx.fillStyle = rmsGrad;
        vuCtx.fillRect(x + inset, meterTop, rmsW, meterH);
        vuCtx.restore();
      }

      // Floating Peak Hold cap line
      const holdNorm = dbToNorm(holdDb);
      if (holdNorm > 0.006) {
        const holdY = Math.max(meterTop, Math.min(meterTop + meterH - 2, Math.round(meterTop + meterH - meterH * holdNorm)));
        vuCtx.fillStyle = clipped || holdDb >= -0.1 ? "#E5484D" : isDark ? "#7C9DC4" : "#345882";
        vuCtx.fillRect(x, holdY, colW, 1.5);
      }

      // Channel label (L / R)
      vuCtx.fillStyle = isDark ? "#5C6876" : "#768290";
      vuCtx.font = "9px 'JetBrains Mono', monospace";
      vuCtx.fillText(label, x + colW / 2, h - 3.5);
    };

    drawChannel(leftX, state.rmsDbL, state.peakDbL, state.holdDbL, state.maxDbL, state.clipL, "L");
    drawChannel(rightX, state.rmsDbR, state.peakDbR, state.holdDbR, state.maxDbR, state.clipR, "R");

    // Mathematically exact dB scale marks down the center (0, 6, 12, 24, 36, 48)
    vuCtx.fillStyle = isDark ? "#5C6876" : "#768290";
    vuCtx.font = "8.5px 'JetBrains Mono', monospace";
    vuCtx.textAlign = "center";
    [0, -6, -12, -24, -36, -48].forEach((db) => {
      const y = Math.round(meterTop + meterH - meterH * dbToNorm(db));
      const clampedY = Math.max(meterTop + 7, Math.min(meterTop + meterH - 2, y + 3));
      vuCtx.fillText(db === 0 ? "0" : String(Math.abs(db)), w / 2, clampedY);
    });
    vuCtx.textAlign = "left";
  }

  // Exact RotaryKnobControl.cs inspired ±50ct Fine Pitch Knob
  function drawRotaryKnob() {
    const ctx = knobCtx;
    const w = knobCanvas.width;
    const h = knobCanvas.height;
    const cx = w / 2;
    const cy = h / 2;
    const r = 9;
    const isDark = document.documentElement.getAttribute("data-theme") !== "light";

    ctx.clearRect(0, 0, w, h);

    // Outer track arc
    ctx.strokeStyle = isDark ? "#2B323E" : "#CAD3DE";
    ctx.lineWidth = 2.2;
    ctx.beginPath();
    ctx.arc(cx, cy, r, Math.PI * 0.75, Math.PI * 2.25);
    ctx.stroke();

    // Active arc from 12 o'clock (-90deg)
    const norm = state.fineCents / 50; // -1..+1
    const centerAng = -Math.PI / 2;
    const valAng = centerAng + norm * (Math.PI * 0.75);
    if (Math.abs(state.fineCents) >= 1) {
      ctx.strokeStyle = "#FF7A3D";
      ctx.beginPath();
      ctx.arc(cx, cy, r, Math.min(centerAng, valAng), Math.max(centerAng, valAng));
      ctx.stroke();
    }

    // Knob cap
    const grad = ctx.createLinearGradient(0, cy - r, 0, cy + r);
    if (isDark) {
      grad.addColorStop(0, "#2F3642");
      grad.addColorStop(1, "#1B1F27");
    } else {
      grad.addColorStop(0, "#FFFFFF");
      grad.addColorStop(1, "#DDE4EC");
    }
    ctx.fillStyle = grad;
    ctx.beginPath();
    ctx.arc(cx, cy, r - 2.3, 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = isDark ? "#465164" : "#A6B2C1";
    ctx.lineWidth = 1;
    ctx.stroke();

    // Pointer line
    ctx.strokeStyle = Math.abs(state.fineCents) >= 1 ? "#FF7A3D" : isDark ? "#D6DFEA" : "#36414F";
    ctx.lineWidth = 1.6;
    ctx.beginPath();
    ctx.moveTo(cx, cy);
    ctx.lineTo(cx + Math.cos(valAng) * (r - 3.2), cy + Math.sin(valAng) * (r - 3.2));
    ctx.stroke();
  }

  // =========================================================================
  // 5. UI SYNCHRONIZATION (Topbar, Tracklist, Inspector Dock, Transport)
  // =========================================================================
  function syncTrackUI() {
    const track = getActiveTrack();
    document.getElementById("aw-track-title").textContent = track.title;
    const badge = document.getElementById("aw-format-badge");
    badge.textContent = track.ext;
    badge.style.background = FORMAT_COLORS[track.ext] || "#FF7A3D";
    document.getElementById("aw-track-dur").textContent = track.duration;
    document.getElementById("aw-track-meta").textContent =
      `${track.hz} Hz · Stereo · ${track.compression === "lossless" ? "Lossless" : "Lossy"} · ${track.bitrate}`;
    document.getElementById("aw-time-total").textContent = track.duration;

    const lufs = state.autoNorm ? -14.0 : track.lufsSt;
    document.getElementById("aw-lufs-live").textContent = `${lufs.toFixed(1)} LUFS`;

    const favBtn = document.getElementById("aw-fav-btn");
    const isFav = state.favorites.has(track.id);
    favBtn.textContent = isFav ? "★" : "☆";
    favBtn.classList.toggle("is-fav", isFav);

    state.specCacheDirty = true;
    resetVuLatches();
    renderTrackTable();
    renderDock();
  }

  function renderTrackTable() {
    const tbody = document.getElementById("aw-track-tbody");
    const q = state.filterText.trim().toLowerCase();
    const terms = q ? q.split(/\s+/) : [];

    const filtered = DEMO_TRACKS.filter((t) => {
      if (state.folder !== "all" && t.folder !== state.folder) return false;
      if (!terms.length) return true;
      const hay = `${t.name} ${t.ext} ${t.compression} sdr:${t.sdr} ${t.artist} ${t.hz}`.toLowerCase();
      return terms.every((term) => hay.includes(term));
    });

    document.getElementById("aw-file-count").textContent = `${filtered.length} files`;
    tbody.innerHTML = filtered
      .map((t) => {
        const active = t.id === state.activeTrackId ? "active" : "";
        const iconSrc = `assets/file-icons/${t.ext.toLowerCase()}.png`;
        return `<tr class="${active}" data-track-id="${t.id}">
          <td>
            <div class="aw-track-name-cell">
              <img src="${iconSrc}" alt="${t.ext}" class="aw-ext-icon" width="16" height="16" />
              <span>${t.name}</span>
            </div>
          </td>
          <td class="mono">${t.ext}</td>
          <td class="mono">${t.duration.slice(0, 6)}</td>
          <td class="mono">${t.hz}</td>
          <td class="mono">${t.sdr}</td>
          <td>${t.compression}</td>
        </tr>`;
      })
      .join("");
  }

  function renderDock() {
    const body = document.getElementById("aw-dock-body");
    const track = getActiveTrack();
    document.getElementById("aw-marker-count").textContent = `(${state.markers.length})`;

    if (state.dockTab === "inspect") {
      const normGain = (-14.0 - track.lufsInt).toFixed(1);
      body.innerHTML = `
        <div class="inspect-row"><span class="inspect-k">File name</span><span class="inspect-v" title="${track.name}">${track.name}</span></div>
        <div class="inspect-row"><span class="inspect-k">Format</span><span class="inspect-v mono">${track.ext}</span></div>
        <div class="inspect-row"><span class="inspect-k">Duration</span><span class="inspect-v mono">${track.duration}</span></div>
        <div class="inspect-row"><span class="inspect-k">Sample rate</span><span class="inspect-v mono">${track.hz.toLocaleString()} Hz</span></div>
        <div class="inspect-row"><span class="inspect-k">Channels</span><span class="inspect-v">${track.channels}</span></div>
        <div class="inspect-row"><span class="inspect-k">Bit depth</span><span class="inspect-v mono">${track.bits}</span></div>
        <div class="inspect-row"><span class="inspect-k">Bitrate</span><span class="inspect-v mono">${track.bitrate}</span></div>
        <div class="inspect-row"><span class="inspect-k">Integrated</span><span class="inspect-v mono">${track.lufsInt.toFixed(1)} LUFS</span></div>
        <div class="inspect-row"><span class="inspect-k">Short-Term Max</span><span class="inspect-v mono">${track.lufsSt.toFixed(1)} LUFS</span></div>
        <div class="inspect-row"><span class="inspect-k">True Peak</span><span class="inspect-v mono">${track.truePeak.toFixed(2)} dBTP</span></div>
        <div class="inspect-row"><span class="inspect-k">Norm (-14)</span><span class="inspect-v mono">${Number(normGain) >= 0 ? "+" : ""}${normGain} dB</span></div>
      `;
    } else if (state.dockTab === "markers") {
      if (!state.markers.length) {
        body.innerHTML = `<div class="dock-empty">No cue markers yet. Press <b>+ Marker (M)</b> to drop one at the playhead.</div>`;
        return;
      }
      body.innerHTML = state.markers
        .map((m, i) => {
          const ts = formatTime(m.pos * track.durationSec);
          return `<div class="dock-list-item" data-jump-pos="${m.pos}">
            <span><strong class="mono" style="color:var(--accent)">#${i + 1}</strong> ${m.label}</span>
            <span class="mono" style="color:var(--text-muted)">${ts}</span>
          </div>`;
        })
        .join("");
    } else if (state.dockTab === "fav") {
      const favTracks = DEMO_TRACKS.filter((t) => state.favorites.has(t.id));
      if (!favTracks.length) {
        body.innerHTML = `<div class="dock-empty">Click ☆ in the top bar to bookmark tracks.</div>`;
        return;
      }
      body.innerHTML = favTracks
        .map(
          (t) => `<div class="dock-list-item" data-load-track="${t.id}">
            <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">★ ${t.title}</span>
            <span class="mono" style="color:var(--text-muted)">${t.ext}</span>
          </div>`
        )
        .join("");
    } else {
      body.innerHTML = `
        <div class="dock-list-item"><span>📂 D:\\Samples\\Selected_Vocals</span><span class="mono" style="color:var(--accent)">Copy</span></div>
        <div class="dock-list-item"><span>📂 D:\\Sets\\Club_Ready_2026</span><span class="mono" style="color:var(--accent)">Move</span></div>
        <div class="dock-empty" style="padding-top:4px;">Drop tracks onto Batch Target folders for 1-click Copy / Move sorting.</div>
      `;
    }
  }

  function updateSpecMixUI() {
    const pct = Math.round(state.specMix * 100);
    document.getElementById("aw-spec-mix").value = String(pct);
    const bothBtn = document.getElementById("aw-mode-both");
    bothBtn.textContent = pct === 0 ? "Wave" : pct === 100 ? "Spec" : `Both ${pct}%`;
    document.getElementById("aw-mode-wave").classList.toggle("active", pct === 0);
    document.getElementById("aw-mode-spec").classList.toggle("active", pct === 100);
  }

  function updateZoomUI() {
    document.getElementById("aw-zoom-reset").textContent = `${Math.round(state.zoom * 100)}%`;
    const maxStart = Math.max(0, 1 - 1 / state.zoom);
    state.viewStart = Math.max(0, Math.min(maxStart, state.viewStart));
    state.specCacheDirty = true;
  }

  function updatePitchUI() {
    const totalSemis = state.pitchSemis + state.fineCents / 100;
    const ratio = Math.pow(2, totalSemis / 12);
    const sign = state.pitchSemis > 0 ? "+" : "";
    document.getElementById("aw-pitch-reset").textContent = `${ratio.toFixed(2)}x (${sign}${state.pitchSemis}st)`;
    const centsEl = document.getElementById("aw-cents-readout");
    centsEl.textContent = `${state.fineCents > 0 ? "+" : ""}${state.fineCents}ct`;
    centsEl.classList.toggle("nonzero", Math.abs(state.fineCents) >= 1);
    drawRotaryKnob();
  }

  function switchSlot(slot) {
    state.slot = slot;
    state.activeTrackId = slot === "A" ? state.slotATrackId : state.slotBTrackId;
    document.getElementById("aw-slot-a").classList.toggle("active", slot === "A");
    document.getElementById("aw-slot-b").classList.toggle("active", slot === "B");
    syncTrackUI();
  }

  function cycleAnalyzer() {
    state.analyzerIndex = (state.analyzerIndex + 1) % ANALYZER_MODES.length;
    const mode = ANALYZER_MODES[state.analyzerIndex];
    document.getElementById("aw-analyzer-label").textContent = mode.label;
    document.getElementById("aw-analyzer-cycle").classList.toggle("active", state.analyzerIndex !== 0);
    const badge = document.getElementById("aw-analyzer-badge");
    badge.hidden = !mode.badge;
    badge.textContent = mode.badge;
    document.getElementById("aw-sf-modes").hidden = mode.id !== "soundfield";
  }

  function addMarkerAtPlayhead() {
    state.markers.push({
      pos: state.progress,
      label: `Cue ${state.markers.length + 1}`
    });
    state.markers.sort((a, b) => a.pos - b.pos);
    state.dockTab = "markers";
    document.querySelectorAll(".aw-dock-tab").forEach((b) =>
      b.classList.toggle("active", b.dataset.dock === "markers")
    );
    renderDock();
  }

  // =========================================================================
  // 6. MAIN ANIMATION LOOP
  // =========================================================================
  let lastFrameMs = performance.now();

  function tick(nowMs) {
    const dt = Math.min(0.1, (nowMs - lastFrameMs) / 1000);
    lastFrameMs = nowMs;

    const track = getActiveTrack();
    if (state.playing) {
      const speed = state.tempoLock ? 1 : Math.pow(2, (state.pitchSemis + state.fineCents / 100) / 12);
      state.progress += (dt * speed) / track.durationSec;

      if (state.selection) {
        const s0 = Math.min(state.selection.start, state.selection.end);
        const s1 = Math.max(state.selection.start, state.selection.end);
        if (s1 - s0 > 0.005 && (state.progress >= s1 || state.progress < s0)) {
          state.progress = s0;
        }
      } else if (state.progress >= 1) {
        state.progress = 0;
      }
      document.getElementById("aw-time-now").textContent = formatTime(state.progress * track.durationSec);
    }

    // Resize & render main canvas
    const dpr = window.devicePixelRatio || 1;
    const rect = mainCanvas.getBoundingClientRect();
    if (rect.width > 10 && rect.height > 10) {
      const targetW = Math.round(rect.width * dpr);
      const targetH = Math.round(rect.height * dpr);
      if (mainCanvas.width !== targetW || mainCanvas.height !== targetH) {
        mainCanvas.width = targetW;
        mainCanvas.height = targetH;
        state.specCacheDirty = true;
      }
      mainCtx.setTransform(dpr, 0, 0, dpr, 0, 0);

      const mode = ANALYZER_MODES[state.analyzerIndex].id;
      if (mode === "wave") renderWaveformView(rect.width, rect.height);
      else if (mode === "freq-log") renderFreqAnalyzerView(rect.width, rect.height, nowMs, true);
      else if (mode === "freq-lin") renderFreqAnalyzerView(rect.width, rect.height, nowMs, false);
      else renderSoundFieldView(rect.width, rect.height, nowMs);
    }

    renderVuMeter(nowMs, dt);
    requestAnimationFrame(tick);
  }

  // =========================================================================
  // 7. INTERACTIVE CANVAS & CONTROL EVENTS
  // =========================================================================
  let draggingCanvas = false;
  let dragStartNorm = 0;

  function canvasNormX(evt) {
    const rect = mainCanvas.getBoundingClientRect();
    return Math.max(0, Math.min(1, (evt.clientX - rect.left) / rect.width));
  }

  mainCanvas.addEventListener("mousedown", (e) => {
    if (e.button === 2) return;
    draggingCanvas = true;
    const nx = canvasNormX(e);
    const mode = ANALYZER_MODES[state.analyzerIndex].id;

    if (mode === "wave") {
      const pos = state.viewStart + nx / state.zoom;
      dragStartNorm = pos;
      state.progress = Math.max(0, Math.min(1, pos));
      document.getElementById("aw-time-now").textContent = formatTime(
        state.progress * getActiveTrack().durationSec
      );
    } else if (mode === "freq-log" || mode === "freq-lin") {
      dragStartNorm = nx;
      state.bandIso = null;
    }
  });

  window.addEventListener("mousemove", (e) => {
    if (!draggingCanvas) return;
    const nx = canvasNormX(e);
    const mode = ANALYZER_MODES[state.analyzerIndex].id;
    if (mode === "wave") {
      const pos = Math.max(0, Math.min(1, state.viewStart + nx / state.zoom));
      if (Math.abs(pos - dragStartNorm) > 0.008) {
        state.selection = { start: dragStartNorm, end: pos };
      }
    } else if (mode === "freq-log" || mode === "freq-lin") {
      if (Math.abs(nx - dragStartNorm) > 0.02) {
        state.bandIso = { f0: dragStartNorm, f1: nx };
      }
    }
  });

  window.addEventListener("mouseup", () => {
    draggingCanvas = false;
  });

  mainCanvas.addEventListener("contextmenu", (e) => {
    e.preventDefault();
    const mode = ANALYZER_MODES[state.analyzerIndex].id;
    if (mode === "wave") state.selection = null;
    else state.bandIso = null;
  });

  mainCanvas.addEventListener(
    "wheel",
    (e) => {
      if (ANALYZER_MODES[state.analyzerIndex].id !== "wave") return;
      e.preventDefault();
      const nx = canvasNormX(e);
      const anchor = state.viewStart + nx / state.zoom;
      const factor = e.deltaY < 0 ? 1.35 : 1 / 1.35;
      state.zoom = Math.max(1, Math.min(16, state.zoom * factor));
      state.viewStart = anchor - nx / state.zoom;
      updateZoomUI();
    },
    { passive: false }
  );

  // Rotary Fine Pitch Knob drag & wheel
  let draggingKnob = false;
  let knobStartY = 0;
  let knobStartCents = 0;
  const fineWrap = document.querySelector(".aw-fine-wrap");

  fineWrap.addEventListener("mousedown", (e) => {
    draggingKnob = true;
    knobStartY = e.clientY;
    knobStartCents = state.fineCents;
  });

  window.addEventListener("mousemove", (e) => {
    if (!draggingKnob) return;
    const dy = knobStartY - e.clientY;
    state.fineCents = Math.max(-50, Math.min(50, Math.round(knobStartCents + dy * 0.7)));
    updatePitchUI();
  });

  window.addEventListener("mouseup", () => {
    draggingKnob = false;
  });

  fineWrap.addEventListener(
    "wheel",
    (e) => {
      e.preventDefault();
      const step = e.shiftKey ? 1 : 5;
      state.fineCents = Math.max(-50, Math.min(50, state.fineCents + (e.deltaY < 0 ? step : -step)));
      updatePitchUI();
    },
    { passive: false }
  );

  fineWrap.addEventListener("dblclick", () => {
    state.fineCents = 0;
    updatePitchUI();
  });

  // =========================================================================
  // 8. SHORTCUTS DATA & TABLE RENDERER
  // =========================================================================
  const SHORTCUTS = [
    { cat: "playback", context: "Playback & Compare", keys: ["Space"], action: "Play / Pause (auto-loops active selection)" },
    { cat: "playback", context: "Playback & Compare", keys: ["Enter", "Double-click"], action: "Load & play track / open ZIP·RAR·7z archive" },
    { cat: "playback", context: "Playback & Compare", keys: ["L"], action: "Toggle loop on active selection" },
    { cat: "playback", context: "Playback & Compare", keys: ["B"], action: "Switch seamlessly between Compare Slot A ↔ B" },
    { cat: "playback", context: "Playback & Compare", keys: ["N"], action: "Toggle Auto-Normalize (-14 LUFS)" },
    { cat: "playback", context: "Playback & Compare", keys: ["Alt + M"], action: "Toggle Mono monitoring" },
    { cat: "playback", context: "Playback & Compare", keys: ["Drag → A / B"], action: "Drop file onto Compare Slot A or B" },
    { cat: "waveform", context: "Waveform & Pitch", keys: ["+", "-", "Mouse Wheel"], action: "Horizontal zoom in / out (up to 128×)" },
    { cat: "waveform", context: "Waveform & Pitch", keys: ["0"], action: "Reset horizontal zoom to 100%" },
    { cat: "waveform", context: "Waveform & Pitch", keys: ["Shift + Wheel", "Middle-drag"], action: "Pan zoomed waveform / spectrogram" },
    { cat: "waveform", context: "Waveform & Pitch", keys: ["Left-drag", "Right-click"], action: "Select region / clear selection" },
    { cat: "waveform", context: "Waveform & Pitch", keys: ["Fine Pitch Knob / Wheel"], action: "Fine-tune pitch by ±50 cents (Shift: ultra-fine, Double-click: reset)" },
    { cat: "analyzers", context: "Analyzers & Meters", keys: ["F12"], action: "Cycle: Waveform → Freq: Log → Freq: Lin → Sound Field" },
    { cat: "analyzers", context: "Analyzers & Meters", keys: ["Left-drag (Freq)"], action: "Isolate & solo frequency band (48 dB/oct)" },
    { cat: "analyzers", context: "Analyzers & Meters", keys: ["Click / Right-click (Freq)"], action: "Clear frequency band isolation" },
    { cat: "analyzers", context: "Analyzers & Meters", keys: ["Click VU Top"], action: "Reset peak hold & clip indicators" },
    { cat: "analyzers", context: "Analyzers & Meters", keys: ["5.1 / 7.1 Channel Click"], action: "Mute channel (Right-click / Shift+Click: Solo)" },
    { cat: "markers", context: "Markers & Browser", keys: ["M", "[ ]", "1–9"], action: "Add marker / jump prev-next / jump to marker #1–9" },
    { cat: "markers", context: "Markers & Browser", keys: ["Ctrl + F", "Esc"], action: "Focus / exit tag & filename filter" },
    { cat: "markers", context: "Markers & Browser", keys: ["Right-click Header"], action: "Choose columns & Auto-size" },
    { cat: "markers", context: "Markers & Browser", keys: ["F1"], action: "Open / close in-app Shortcuts overview" }
  ];

  function renderShortcutsRows(cat) {
    const items = cat === "all" ? SHORTCUTS : SHORTCUTS.filter((s) => s.cat === cat);
    return items
      .map(
        (s) => `<tr>
          <td>${s.context}</td>
          <td>${s.keys.map((k) => `<kbd>${k}</kbd>`).join(" / ")}</td>
          <td>${s.action}</td>
        </tr>`
      )
      .join("");
  }

  function renderShortcutsTable(cat = "all") {
    document.getElementById("shortcuts-tbody").innerHTML = renderShortcutsRows(cat);
  }

  function openShortcutsModal() {
    const modal = document.getElementById("shortcuts-modal");
    document.getElementById("modal-shortcuts-body").innerHTML =
      `<table class="shortcuts-table"><thead><tr><th>Context</th><th>Shortcut</th><th>Action</th></tr></thead><tbody>${renderShortcutsRows("all")}</tbody></table>`;
    modal.hidden = false;
  }

  function closeShortcutsModal() {
    document.getElementById("shortcuts-modal").hidden = true;
  }

  // =========================================================================
  // 9. GITHUB LIVE METADATA HYDRATION (graceful fallback to v1.0.0)
  // =========================================================================
  async function hydrateFromGitHub() {
    try {
      const [repoRes, relRes] = await Promise.all([
        fetch("https://api.github.com/repos/bascurtiz/AudioWave-Player"),
        fetch("https://api.github.com/repos/bascurtiz/AudioWave-Player/releases/latest")
      ]);

      if (repoRes.ok) {
        const repo = await repoRes.json();
        if (typeof repo.stargazers_count === "number" && repo.stargazers_count > 0) {
          const starsEl = document.getElementById("nav-stars");
          starsEl.textContent = `★ ${repo.stargazers_count}`;
          starsEl.hidden = false;
        }
      }

      if (relRes.ok) {
        const rel = await relRes.json();
        const tag = rel.tag_name || "v1.0.0";
        const exeAsset = (rel.assets || []).find((a) => a.name && a.name.endsWith(".exe"));
        const sizeMb = exeAsset ? `${(exeAsset.size / (1024 * 1024)).toFixed(1)} MB` : "77.2 MB";

        document.getElementById("nav-version").textContent = tag;
        document.querySelectorAll(".js-release-tag").forEach((el) => (el.textContent = tag));

        if (exeAsset && exeAsset.browser_download_url) {
          document.querySelectorAll(".js-download-link").forEach((a) => {
            a.href = exeAsset.browser_download_url;
          });
          document.getElementById("dl-filename").textContent = exeAsset.name;
          document.getElementById("dl-size").textContent = sizeMb;
        }
        if (rel.published_at) {
          const dateStr = new Date(rel.published_at).toLocaleDateString("en-US", {
            year: "numeric",
            month: "short",
            day: "numeric"
          });
          document.getElementById("dl-release-date").textContent = `GitHub Releases (${tag} · ${dateStr})`;
        }
      }
    } catch {
      // Offline or rate-limited — static v1.0.0 defaults remain cleanly visible
    }
  }

  // =========================================================================
  // 10. WIRE ALL CONTROLS & KEYBOARD SHORTCUTS
  // =========================================================================
  function bindEvents() {
    document.getElementById("theme-toggle").addEventListener("click", toggleTheme);
    document.getElementById("aw-gui-theme").addEventListener("click", toggleTheme);

    // Interactive vs Real Screenshot toggle
    const btnInteractive = document.getElementById("mode-interactive");
    const btnScreenshot = document.getElementById("mode-screenshot");
    const interactiveGui = document.getElementById("interactive-gui");
    const screenshotView = document.getElementById("screenshot-view");

    btnInteractive.addEventListener("click", () => {
      btnInteractive.classList.add("active");
      btnInteractive.setAttribute("aria-selected", "true");
      btnScreenshot.classList.remove("active");
      btnScreenshot.setAttribute("aria-selected", "false");
      interactiveGui.hidden = false;
      screenshotView.hidden = true;
      state.specCacheDirty = true;
    });

    btnScreenshot.addEventListener("click", () => {
      btnScreenshot.classList.add("active");
      btnScreenshot.setAttribute("aria-selected", "true");
      btnInteractive.classList.remove("active");
      btnInteractive.setAttribute("aria-selected", "false");
      interactiveGui.hidden = true;
      screenshotView.hidden = false;
    });

    // Playback transport
    const setPlaying = (val) => {
      state.playing = val;
      document.getElementById("aw-play-btn").textContent = val ? "⏸" : "▶";
      document.getElementById("aw-play-status").textContent = val ? "PLAYING" : "PAUSED";
    };

    document.getElementById("aw-play-btn").addEventListener("click", () => setPlaying(!state.playing));
    document.getElementById("aw-stop-btn").addEventListener("click", () => {
      setPlaying(false);
      state.progress = 0;
      document.getElementById("aw-time-now").textContent = "0:00.000";
    });
    document.getElementById("aw-loop-btn").addEventListener("click", (e) => {
      state.loop = !state.loop;
      e.currentTarget.classList.toggle("active", state.loop);
    });
    document.getElementById("aw-prev-btn").addEventListener("click", () => {
      const idx = DEMO_TRACKS.findIndex((t) => t.id === state.activeTrackId);
      const next = DEMO_TRACKS[(idx - 1 + DEMO_TRACKS.length) % DEMO_TRACKS.length];
      state.activeTrackId = next.id;
      if (state.slot === "A") state.slotATrackId = next.id;
      else state.slotBTrackId = next.id;
      state.progress = 0.12;
      syncTrackUI();
    });
    document.getElementById("aw-next-btn").addEventListener("click", () => {
      const idx = DEMO_TRACKS.findIndex((t) => t.id === state.activeTrackId);
      const next = DEMO_TRACKS[(idx + 1) % DEMO_TRACKS.length];
      state.activeTrackId = next.id;
      if (state.slot === "A") state.slotATrackId = next.id;
      else state.slotBTrackId = next.id;
      state.progress = 0.12;
      syncTrackUI();
    });

    // A/B comparison
    document.getElementById("aw-slot-a").addEventListener("click", () => switchSlot("A"));
    document.getElementById("aw-slot-b").addEventListener("click", () => switchSlot("B"));
    document.getElementById("aw-slot-swap").addEventListener("click", () =>
      switchSlot(state.slot === "A" ? "B" : "A")
    );

    // Silence, Marker, Fav, Shortcuts
    document.getElementById("aw-silence-toggle").addEventListener("change", (e) => {
      state.showSilence = e.target.checked;
    });
    document.getElementById("aw-add-marker").addEventListener("click", addMarkerAtPlayhead);
    document.getElementById("aw-fav-btn").addEventListener("click", () => {
      const id = state.activeTrackId;
      if (state.favorites.has(id)) state.favorites.delete(id);
      else state.favorites.add(id);
      syncTrackUI();
    });
    document.getElementById("aw-shortcuts-btn").addEventListener("click", openShortcutsModal);
    document.getElementById("modal-close").addEventListener("click", closeShortcutsModal);
    document.getElementById("shortcuts-modal").addEventListener("click", (e) => {
      if (e.target.id === "shortcuts-modal") closeShortcutsModal();
    });

    // Wave ↔ Spec crossfade & scale & zoom
    document.getElementById("aw-spec-mix").addEventListener("input", (e) => {
      state.specMix = Number(e.target.value) / 100;
      updateSpecMixUI();
    });
    document.getElementById("aw-mode-wave").addEventListener("click", () => {
      state.specMix = 0;
      updateSpecMixUI();
    });
    document.getElementById("aw-mode-spec").addEventListener("click", () => {
      state.specMix = 1;
      updateSpecMixUI();
    });
    document.getElementById("aw-mode-both").addEventListener("click", () => {
      state.specMix = 0.5;
      updateSpecMixUI();
    });
    document.getElementById("aw-scale-toggle").addEventListener("click", (e) => {
      state.linearScale = !state.linearScale;
      e.currentTarget.textContent = state.linearScale ? "Lin" : "Log";
      state.specCacheDirty = true;
    });
    document.getElementById("aw-zoom-in").addEventListener("click", () => {
      state.zoom = Math.min(16, state.zoom * 2);
      updateZoomUI();
    });
    document.getElementById("aw-zoom-out").addEventListener("click", () => {
      state.zoom = Math.max(1, state.zoom / 2);
      updateZoomUI();
    });
    document.getElementById("aw-zoom-reset").addEventListener("click", () => {
      state.zoom = 1;
      state.viewStart = 0;
      updateZoomUI();
    });

    // Analyzer & Sound Field modes
    document.getElementById("aw-analyzer-cycle").addEventListener("click", cycleAnalyzer);
    document.getElementById("aw-sf-modes").addEventListener("click", (e) => {
      const btn = e.target.closest("[data-sf]");
      if (!btn) return;
      state.sfMode = btn.dataset.sf;
      document.querySelectorAll("[data-sf]").forEach((b) => b.classList.toggle("active", b === btn));
    });

    // VU reset peak hold & clip latch
    document.querySelector(".aw-vu-canvas-wrap").addEventListener("click", resetVuLatches);

    // Folder tree
    document.getElementById("aw-folder-tree").addEventListener("click", (e) => {
      const li = e.target.closest("[data-folder]");
      if (!li) return;
      state.folder = li.dataset.folder;
      document.querySelectorAll(".aw-tree-item").forEach((el) => el.classList.toggle("active", el === li));
      const pathMap = {
        all: "C:\\Users\\user\\Music",
        acapellas: "C:\\Users\\user\\Music\\Acapellas",
        masters: "C:\\Users\\user\\Music\\Masters 24-bit",
        samples: "C:\\Users\\user\\Music\\Drum Breaks.zip"
      };
      document.getElementById("aw-current-path").textContent = pathMap[state.folder] || "C:\\Users\\user\\Music";
      renderTrackTable();
    });

    // Track filter & row selection
    document.getElementById("aw-track-filter").addEventListener("input", (e) => {
      state.filterText = e.target.value;
      renderTrackTable();
    });
    document.getElementById("aw-track-tbody").addEventListener("click", (e) => {
      const row = e.target.closest("tr[data-track-id]");
      if (!row) return;
      state.activeTrackId = row.dataset.trackId;
      if (state.slot === "A") state.slotATrackId = state.activeTrackId;
      else state.slotBTrackId = state.activeTrackId;
      state.progress = 0.25;
      setPlaying(true);
      syncTrackUI();
    });

    // Inspector dock tabs & jump clicks
    document.querySelector(".aw-dock-tabs").addEventListener("click", (e) => {
      const btn = e.target.closest("[data-dock]");
      if (!btn) return;
      state.dockTab = btn.dataset.dock;
      document.querySelectorAll(".aw-dock-tab").forEach((b) => b.classList.toggle("active", b === btn));
      renderDock();
    });
    document.getElementById("aw-dock-body").addEventListener("click", (e) => {
      const jump = e.target.closest("[data-jump-pos]");
      if (jump) {
        state.progress = Number(jump.dataset.jumpPos);
        document.getElementById("aw-time-now").textContent = formatTime(
          state.progress * getActiveTrack().durationSec
        );
        return;
      }
      const load = e.target.closest("[data-load-track]");
      if (load) {
        state.activeTrackId = load.dataset.loadTrack;
        syncTrackUI();
      }
    });

    // Pitch, Norm, Monitor, Volume
    document.getElementById("aw-tempo-lock").addEventListener("change", (e) => {
      state.tempoLock = e.target.checked;
    });
    document.getElementById("aw-pitch-slider").addEventListener("input", (e) => {
      state.pitchSemis = Number(e.target.value);
      updatePitchUI();
    });
    document.getElementById("aw-pitch-reset").addEventListener("click", () => {
      state.pitchSemis = 0;
      state.fineCents = 0;
      document.getElementById("aw-pitch-slider").value = "0";
      updatePitchUI();
    });
    document.getElementById("aw-norm-btn").addEventListener("click", (e) => {
      state.autoNorm = !state.autoNorm;
      e.currentTarget.classList.toggle("active", state.autoNorm);
      syncTrackUI();
    });
    document.getElementById("aw-monitor-btn").addEventListener("click", (e) => {
      state.monitorIndex = (state.monitorIndex + 1) % MONITOR_MODES.length;
      e.currentTarget.textContent = `MONITOR: ${MONITOR_MODES[state.monitorIndex]}`;
      e.currentTarget.classList.toggle("active", state.monitorIndex !== 0);
    });
    document.getElementById("aw-vol-bar").addEventListener("click", (e) => {
      const rect = e.currentTarget.getBoundingClientRect();
      state.volume = Math.max(0, Math.min(100, Math.round(((e.clientX - rect.left) / rect.width) * 100)));
      document.getElementById("aw-vol-fill").style.width = `${state.volume}%`;
      document.getElementById("aw-vol-text").textContent = String(state.volume);
    });

    // Shortcuts section filter tabs
    document.getElementById("shortcut-tabs").addEventListener("click", (e) => {
      const btn = e.target.closest("[data-cat]");
      if (!btn) return;
      document.querySelectorAll(".shortcut-tab").forEach((b) => b.classList.toggle("active", b === btn));
      renderShortcutsTable(btn.dataset.cat);
    });

    // Copy PowerShell build snippet
    document.getElementById("copy-build-cmd").addEventListener("click", async (e) => {
      const btn = e.currentTarget;
      const text = document.getElementById("build-code").textContent;
      try {
        await navigator.clipboard.writeText(text);
        btn.textContent = "Copied!";
        setTimeout(() => (btn.textContent = "Copy"), 1600);
      } catch {
        btn.textContent = "Select & Copy";
      }
    });

    // Global studio keyboard shortcuts (F1, F12, B, M, N, Esc — ignoring when typing in inputs)
    window.addEventListener("keydown", (e) => {
      const tag = document.activeElement?.tagName;
      const typing = tag === "INPUT" || tag === "TEXTAREA";

      if (e.key === "F1") {
        e.preventDefault();
        const modal = document.getElementById("shortcuts-modal");
        if (modal.hidden) openShortcutsModal();
        else closeShortcutsModal();
        return;
      }
      if (e.key === "Escape") {
        closeShortcutsModal();
        if (typing) document.activeElement.blur();
        return;
      }
      if (typing) return;

      if (e.key === "F12") {
        e.preventDefault();
        cycleAnalyzer();
      } else if (e.key === "b" || e.key === "B") {
        switchSlot(state.slot === "A" ? "B" : "A");
      } else if (e.key === "m" || e.key === "M") {
        if (e.altKey) {
          state.monitorIndex = state.monitorIndex === 1 ? 0 : 1;
          const btn = document.getElementById("aw-monitor-btn");
          btn.textContent = `MONITOR: ${MONITOR_MODES[state.monitorIndex]}`;
          btn.classList.toggle("active", state.monitorIndex !== 0);
        } else {
          addMarkerAtPlayhead();
        }
      } else if (e.key === "n" || e.key === "N") {
        state.autoNorm = !state.autoNorm;
        document.getElementById("aw-norm-btn").classList.toggle("active", state.autoNorm);
        syncTrackUI();
      }
    });
  }

  // Initialize
  bindEvents();
  updateSpecMixUI();
  updatePitchUI();
  syncTrackUI();
  renderShortcutsTable("all");
  hydrateFromGitHub();
  requestAnimationFrame(tick);
})();
