# SpeakerSync · Multi-Speaker Sync Player

[![CI](https://github.com/liuzilong1095/SpeakerSync/actions/workflows/ci.yml/badge.svg)](https://github.com/liuzilong1095/SpeakerSync/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/liuzilong1095/SpeakerSync)](https://github.com/liuzilong1095/SpeakerSync/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-58e3c1.svg)](LICENSE)

**Language:** [简体中文](README.md) | English

SpeakerSync detects every speaker connected to your Windows PC (every active WASAPI render endpoint) and plays the same audio to all selected speakers in sync. It supports live hot-plugging, per-device latency compensation, clock-drift correction, **per-speaker channel routing (stereo / left / right / mono)** and a **live Chinese / English UI switch** — no "Stereo Mix" device and no external virtual mixer required.

![SpeakerSync UI (English)](docs/screenshot-en.png)

> 中文文档见 [README.md](README.md)。

---

## 1. Quick Start

| Item | Details |
| --- | --- |
| Download | Grab `SpeakerSync.exe` from GitHub **Releases** (single-file build, ~0.9 MB), or publish it yourself with the command below |
| Requirements | Windows 10 / 11 (x64) with the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |
| Build from source | `dotnet build SpeakerSync.sln -c Release`; `dotnet publish src/SpeakerSync.App/SpeakerSync.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish` |
| Unit tests | `dotnet test tests/SpeakerSync.Tests/SpeakerSync.Tests.csproj` |
| Settings | `%APPDATA%\SpeakerSync\settings.json` (language, volume, loop, auto-add, and per-device selection / channel / delay / gain / expanded state) |

**Workflow:** open the app → confirm the speakers you want in **Output Speakers** (all enabled by default) → pick **Audio File / System Audio / Test Tone** → press Play.
Click **Edit** on a speaker card to set its **Channel** (Stereo / Left / Right / Mono), **Delay offset** and **Gain trim** — for example, assign Left to the left speaker and Right to the right speaker to split a stereo mix across two speakers; changes apply instantly during playback.
You can also drag & drop an audio file anywhere on the window. Keyboard: `Space` play/pause, `←` / `→` seek ∓5 s, `Esc` stop.

**UI language (中文 / English):** click the **中文 | EN** segmented button in the top-right corner. Every label — card status, toasts, source panel, file dialog, device categories and error messages — refreshes immediately without restarting or interrupting playback. Your choice is saved; on first launch the app follows the Windows display language (Chinese → 中文, otherwise → English).

---

## 2. Inputs (Audio Sources)

Every source is converted to **48 kHz / 16-bit / stereo PCM** before entering the engine, so files with different sample rates and speakers with different capabilities all stay on the same timeline.

| Source | Description | Seek / Loop |
| --- | --- | --- |
| **Audio File** | Local files: WAV, MP3, FLAC, M4A, AAC, WMA, AIFF, MP4 (WAV/MP3/AIFF via NAudio's built-in decoders, the rest via Windows Media Foundation). Click to browse, drag & drop, seek on the progress bar, loop | Yes |
| **System Audio** | WASAPI Loopback captures whatever the default playback device is currently playing (browser, player, games) and mirrors it to all selected speakers. The capture device is excluded from the outputs by default to avoid feedback; you can re-enable it manually (echo may occur) | No (live stream) |
| **Test Tone** | 440 Hz stereo sine wave with fade-in/out, for verifying sync and tuning delay offset / gain | No (continuous) |

> System Audio relies on WASAPI Loopback (built into Windows since Vista) — you do **not** need to enable the "Stereo Mix" recording device. When the default playback device changes, the loopback capture is rebuilt automatically.

---

## 3. Output

- **One independent WASAPI shared-mode output per speaker**: each selected speaker gets its own `WasapiOut` (`AudioClientShareMode.Shared`) at 48 kHz / 16-bit / stereo with a 50 ms requested buffer. Shared mode works with virtually every sound card, USB DAC, Bluetooth speaker, HDMI display audio and virtual audio device, and never takes exclusive control away from other apps.
- **Single master clock + per-device ring buffers**: a high-priority feeder thread writes the same PCM frames at 48 kHz to every device's ring buffer (target 100 ms + delay offset + WASAPI pre-roll). The same sample reaches every speaker at the same instant.
- **Adaptive resampling servo (drift control)**: each `SinkWaveProvider` measures its own buffer level against the target and nudges its resampling ratio (up to ±4000 ppm, with deadband and smoothing). This cancels crystal-clock differences between sound cards / USB / Bluetooth devices that would otherwise drift apart over minutes, and keeps each buffer near its target level.
- **Per-device adjustments**:
  - **Channel**: `Stereo` (unchanged, default) / `Left` (both output ports play the left channel) / `Right` (both output ports play the right channel) / `Mono` (left + right mixed at 0.5× to both ports — handy for a single speaker or center channel). Channel mapping happens after resampling interpolation, so the servo keeps working on the original stereo frames, and switching is instant with no stream rebuild. A coloured pill ("Left only" / "Right only" / "Mono mix") appears next to the subtitle even when the card is collapsed.
  - **Delay offset 0–500 ms**: prepends silence to slower devices (typically Bluetooth speakers) so the other speakers wait for them and everything sounds aligned.
  - **Gain trim −12 to +6 dB**: compensates for sensitivity differences between speakers.
  - Master volume 0–100%.
- **Live status**: each card shows playing / waiting / error state, buffer milliseconds, servo correction in ppm, peak level meter and underrun count. The **Sync Engine** panel summarises the master clock format, output buffer, correction range and output latency.

---

## 4. Platform Support

| Platform | Status | Notes |
| --- | --- | --- |
| **Windows 10 / 11 (x64)** | ✅ Fully supported | Built on Windows Core Audio (WASAPI + `IMMNotificationClient`) |
| Windows 8.1 / 7 | ⚠️ Untested | Depends on .NET 8 and WASAPI Loopback; not verified on real hardware |
| macOS | ❌ Not implemented | Would need a CoreAudio device layer (`AudioObjectAddPropertyListener`, CAHALAudioDevice) |
| Linux | ❌ Not implemented | Would need a PipeWire / PulseAudio device layer |
| Android / iOS | ❌ Not implemented | Mobile OSes do not allow an app to feed multiple independent physical audio outputs |

The architecture is split along platform boundaries: `Core/Devices` (discovery + notifications), `Core/Sources` (audio inputs), `Core/Sync` (engine) and `App` (WinForms UI). Porting to another OS mainly means replacing the device service and WASAPI output with that platform's audio API; the master clock, ring buffers, servo and source decoding can be reused.

---

## 5. Speaker Hot-Plug Detection & Handling

### Detection (`Core/Devices/DeviceService.cs`)

1. **Real-time notifications**: registers an `IMMNotificationClient` with `MMDeviceEnumerator` and listens to `OnDeviceAdded`, `OnDeviceRemoved`, `OnDeviceStateChanged` and `OnDefaultDeviceChanged` (render flow, multimedia role).
2. **Debounce**: bursts of notifications are coalesced by a 160 ms timer so a single plug event triggers only one refresh.
3. **Polling fallback**: every 2 seconds the service re-enumerates active render endpoints and de-duplicates by a fingerprint of device ID, name and default flag. This covers the rare driver that drops a notification; the **Refresh** button forces a manual check too.
4. **Classification**: only active render endpoints are listed, categorised into speakers, headphones, HDMI / digital out, USB audio, Bluetooth audio or virtual audio device.

### When a speaker disconnects (`Core/Sync/SyncEngine.cs`)

- The engine diffs the new device list against its desired outputs and live sinks:
  - **Only the removed device is torn down**: its `WasapiOut` is stopped and disposed; the master clock, ring buffers and playback position of every other speaker are untouched — no interruption, no glitch.
  - **All outputs gone**: the master clock freezes at the current position and the engine enters a *waiting for speakers* state (`IsWaitingForDevices = true`); the UI shows a waiting hint and the source stops being consumed.
  - **Transient open failures**: a failed device gets a 2.5 s retry cooldown so the driver isn't hammered, then it is retried automatically.
- Per-device settings are stored by endpoint ID in `settings.json`, so when the same speaker comes back its selection, channel, delay offset and gain are restored.

### When a speaker connects

- **Hot-add during playback**: if *Auto-add new devices* is on (default), the new speaker joins the selected set automatically; otherwise it simply appears in the list and waits for you to tick it.
- The engine copies the most recent **150 ms** (100 ms target buffer + 50 ms WASAPI pre-roll) from the 3-second history ring buffer, prepends the silence required by its delay offset, and starts its `WasapiOut` at the same master-clock phase. The new speaker joins seamlessly at the currently audible position — playback does not restart and does not begin from the top.
- **After a full disconnect**: when a speaker returns, the engine re-prefills from the frozen position and restarts the master clock.
- **Ticking / unticking a speaker** takes the same add/remove path, so you can add or drop speakers at any time while playing.

### Default device changes

In System Audio mode the app watches the default render device. When it changes, the old `WasapiLoopbackCapture` is disposed and a new one is created on the new default device, and the new capture endpoint is excluded from outputs to prevent feedback.

---

## 6. Sync Architecture at a Glance

```
Sources (file / system loopback / test tone)
        │  resampled to 48 kHz · 16-bit · stereo
        ▼
Master-clock feeder thread (Stopwatch, 10 ms chunks)
        ├──▶ history buffer (3 s, for hot-join)
        ├──▶ Speaker A ring buffer ──▶ SinkWaveProvider (servo ±4000 ppm) ──▶ WasapiOut A
        ├──▶ Speaker B ring buffer ──▶ SinkWaveProvider (servo ±4000 ppm) ──▶ WasapiOut B
        └──▶ Speaker C ring buffer ──▶ SinkWaveProvider (servo + trim silence) ──▶ WasapiOut C
```

- **Common start**: the same frames are written to every buffer with the same timestamp; equal pre-fill means equal starting phase.
- **Continuous alignment**: buffer-level error feeds back into the resampling ratio, cancelling clock differences while holding a ~100 ms cushion against jitter.
- **Channel routing**: each `SinkWaveProvider` maps channels after interpolation (stereo / left only / right only / mono mix), independently per device and switchable live.
- **Intentional delay**: slower devices are delayed as a whole via a `trim` silence prefix so they sound aligned with the rest.
- **Pause / resume / seek**: all outputs are released on pause and rebuilt with fresh pre-fill on resume or seek, avoiding driver-specific pre-roll differences between Pause and Play.

---

## 7. Project Structure & Verification

```
SpeakerSync.sln
├── src/SpeakerSync.Core/            # UI-agnostic audio core (NAudio 2.2.1)
│   ├── Audio/                       # PcmFormat, OutputChannelMode, PcmRingBuffer, SinkWaveProvider, StereoConvertSampleProvider
│   ├── Devices/                     # DeviceService: WASAPI endpoint enumeration + IMMNotificationClient
│   ├── Localization/                # Loc: zh/en resources and runtime language switching
│   ├── Sources/                     # AudioFileSource, LoopbackSource, TestToneSource, IAudioSource
│   └── Sync/                        # SyncEngine, EngineModels, NativeTiming
├── src/SpeakerSync.App/             # WinForms dark-theme UI
│   ├── MainForm.cs / Theme.cs / AppSettings.cs
│   └── Controls/                    # SourcePanel, DeviceListPanel, DeviceCard, TransportBar, SyncInfoPanel, ...
├── tests/SpeakerSync.Tests/         # xUnit tests (27)
├── docs/                            # UI screenshots (Chinese screenshot.png / English screenshot-en.png)
├── README.en.md                     # English documentation
└── tools/SpeakerSync.Smoke/         # Real-device command-line smoke tool
```

Verification performed (on a machine with 2 real render endpoints):

- `dotnet test`: **27/27 passing** — ring buffer, resampling servo, the four channel mappings + live switching, zh/en language switching and localized strings, source generation/decoding, engine configuration and snapshots.
- Real-device smoke runs: test tone + hot-remove during playback, left/right channel split across two devices, file pause/resume/seek/loop, 44.1 kHz file natural end, waiting for the first speaker then hot-adding it; both outputs held 90–102 ms buffers with 0 underruns and servo correction converging to ±100 ppm.
- WASAPI Loopback self-test: captured a 440 Hz tone playing on the default device with stable peak/RMS (peak=145, rms=102.4).
- UI checks: both Chinese and English layouts reviewed in File, System Audio and Test Tone modes; switching language live during playback does not interrupt audio; the preference survives a restart.

---

## 8. Known Limitations

1. **Millisecond-level perceptual sync, not sample-accurate hardware sync**: in WASAPI shared mode every device has its own driver buffer and they cannot share one hardware clock. The master clock + servo + trim keep long-term drift in the millisecond range, but Bluetooth codec jitter (often 30–150 ms) may still require a manual delay offset.
2. **Windows volume mixer still attributes the app to the default device**: SpeakerSync writes directly to each WASAPI endpoint; it neither changes the system default device nor hijacks other apps' volume sliders.
3. **Exclusive mode / hi-res audio**: the app is fixed at 48 kHz / 16-bit shared mode (no WASAPI exclusive or event-driven low-latency mode) for maximum multi-device compatibility; devices that only work in exclusive mode are not taken over.
4. **Bluetooth wake-up latency**: some Bluetooth speakers need 0.5–2 s to wake from standby and may be briefly silent or late right after connecting; once stable, the servo pulls them back to the target buffer.
5. **Windows desktop only**; macOS / Linux need a port of the device and output layers (see section 4).

---

## 9. Contributing & License

- Issues and pull requests are welcome; please make sure `dotnet test` passes first (CI runs it on Windows automatically).
- Test WAV files for the smoke tool are not committed (`tools/SpeakerSync.Smoke/assets/` is git-ignored):
  - Play any file: `dotnet run --project tools/SpeakerSync.Smoke -- file 5 pause seek loop "D:\music\demo.wav"`
  - Test tone with channel routing: `dotnet run --project tools/SpeakerSync.Smoke -- tone 5 channel` (assigns left / right / mono / stereo to devices in turn)
  - Other switches: `trim`, `hotremove`, `hotadd`, `wait`, `loopback`, `loopselftest`
- Released under the [MIT License](LICENSE).
