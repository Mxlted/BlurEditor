# BlurEditor

BlurEditor is a focused Windows 11 utility for one job: open a video, drag rectangular blur masks over private content, and export with NVIDIA HEVC NVENC. It has no accounts, cloud features, telemetry, project setup, or nonlinear-editor machinery.

The intended path is deliberately short:

> Open or drop a video → drag a rectangle → Export

## Current feature set

- Native .NET 10 WPF application with Windows 11 styling, per-monitor DPI awareness, dark/light/system themes, and no browser runtime.
- Open button, drag-and-drop, `Ctrl+O`, and an optional video path passed to the EXE.
- Large aspect-correct preview with playback, scrubbing, seeking, timestamps, and keyboard controls.
- FFmpeg-generated H.264 preview fallback when Windows cannot play the source directly. Proxies are local, temporary, and deleted when the app closes.
- Always-ready rectangular mask tool with multiple masks, selection, move, eight resize handles, delete, duplicate, enable/disable, entire-video timing, and custom timing.
- Three censor styles per mask — **Blur** (`gblur`), **Pixelate** (area downscale + nearest-neighbour upscale) and **Solid** (black fill) — each with Low/Medium/High strength.
- Live preview on the stage: each mask shows an approximation of its censor effect over the playing video, and custom-range masks only render while the playhead is inside their range.
- Editable mask names (auto-named "Blur 1", "Blur 2", …; `F2` or double-click to rename) and a mask inspector with a pixel position/size readout.
- Multi-lane mask timeline under the transport: one lane per mask, drag handles on the selected lane to trim or move a custom range (handles snap to the playhead when close; `Shift` snaps to whole seconds instead), click the ruler to seek.
- Recent files dropdown beside Open (last 8, missing files are pruned).
- Export dropdown with Export As…, Quick Export and a persisted Quality submenu.
- Normalized mask coordinates independent of window size and DPI. Letterbox/pillarbox space cannot create a mask.
- Whole-edit undo/redo for mask creation, deletion, duplication, move, resize, nudge, rename, style, strength, timing, and enable changes — whether made on the stage, in the inspector, or by dragging in the timeline. A drag creates one history entry rather than one entry per mouse move.
- FFmpeg/ffprobe discovery from a bundled folder or PATH, plus an optional settings override.
- Startup and pre-export validation that `hevc_nvenc` exists and can actually initialize on the installed NVIDIA GPU/driver.
- HEVC NVENC quality profiles, machine-readable progress, responsive cancellation, incomplete-file cleanup, MP4 fast-start, audio stream copy where safe, and AAC fallback.
- Save As export and collision-safe Quick Export (`Ctrl+Shift+E`).
- Inline completion/error states, Open Video, Show in Folder, and expandable diagnostics.
- Lightweight local settings and rotating local logs.

## Requirements

- Windows 11 (Windows 10 may work but is not a target).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build. A framework-dependent build needs the .NET 10 Desktop Runtime on the destination machine; a self-contained publish does not.
- `ffmpeg.exe` and `ffprobe.exe` from a Windows FFmpeg build that includes `hevc_nvenc`.
- An NVIDIA GPU with HEVC NVENC support and a sufficiently current NVIDIA display driver.

BlurEditor does not silently fall back to a CPU encoder. If the encoder is missing or cannot initialize, the app explains that export is unavailable and exposes the local FFmpeg details.

## FFmpeg discovery

BlurEditor searches in this order:

1. `tools\ffmpeg` beside `BlurEditor.exe`
2. `ffmpeg` beside `BlurEditor.exe`
3. The application directory
4. Windows `PATH`

For a bundled distribution, place both files here before publishing:

```text
src\BlurEditor\tools\ffmpeg\ffmpeg.exe
src\BlurEditor\tools\ffmpeg\ffprobe.exe
```

The placeholder [tools/ffmpeg/README.txt](src/BlurEditor/tools/ffmpeg/README.txt) is copied to build and publish output. Executables are intentionally ignored by Git and never downloaded at runtime. Settings can point to a different folder containing both binaries.

## Build and run

From a PowerShell prompt at the repository root:

```powershell
dotnet restore BlurEditor.slnx
dotnet build BlurEditor.slnx --configuration Debug
dotnet run --project src\BlurEditor\BlurEditor.csproj
```

Open a specific file on launch:

```powershell
dotnet run --project src\BlurEditor\BlurEditor.csproj -- "C:\Videos\Recording.mp4"
```

Run the dependency-free logic suite:

```powershell
dotnet run --project tests\BlurEditor.LogicTests\BlurEditor.LogicTests.csproj
```

The suite covers same-aspect, letterboxed, pillarboxed, resized, high-DPI, edge, and rotated coordinate mapping; single/multiple/timed filter graphs; output filename collisions; and timing boundaries.

## Release builds

Framework-dependent, single-file Windows x64 publish:

```powershell
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64
```

Self-contained Windows x64 publish (larger, no separately installed .NET runtime required):

```powershell
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64-self-contained
```

Copy the desired FFmpeg executables to `publish\...\tools\ffmpeg` if they were not placed in the source tools folder before publishing. The output can be packaged later with MSIX, WiX, or another Windows installer without changing the application architecture.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+O` | Open video |
| `Ctrl+E` or `Ctrl+S` | Export / Save As |
| `Ctrl+Shift+E` | Quick Export beside the source, using a collision-safe name |
| `Space` | Play / pause |
| `Left` / `Right` | Seek about 1 second |
| `Shift+Left` / `Shift+Right` | Seek about 5 seconds |
| `Ctrl+Left` / `Ctrl+Right` | Seek about one frame using the probed average rate |
| `Home` / `End` | Seek to start / end (also the ⏮ / ⏭ transport buttons) |
| `B` | Focus the blur tool (the tool is already active by default) |
| `Delete` / `Backspace` | Delete selected mask |
| `Escape` | Deselect mask |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` or `Ctrl+Shift+Z` | Redo |
| `I` / `O` | Set selected mask start / end to the playhead |
| `Ctrl+D` | Duplicate selected mask (new id, "… copy" name) |
| `Ctrl+C` | Copy the current timecode |
| `F2` | Rename the selected mask (focuses the inspector name box; double-clicking a mask does the same) |
| `Ctrl+Shift+Arrows` | Nudge the selected mask by one source pixel (one undo entry per press) |
| `Tab` / `Shift+Tab` | Cycle through masks — only while keyboard focus is on the video stage or the mask list; elsewhere `Tab` moves focus normally |

Editing shortcuts do not fire while a text or combo field has focus, and a focused check box or style segment keeps `Space` and the arrow keys for itself. `Alt` combinations are always left to Windows.

## Architecture

The code is intentionally separated along growth boundaries without introducing a large framework:

```text
UI (MainWindow, SettingsWindow)
 ├─ MainWindow.xaml.cs    composition root: wiring, lifecycle, settings, recent files, keyboard routing
 │   ├─ MainWindow.Playback.cs  MediaElement control, seek, tick timer, transport
 │   ├─ MainWindow.Masks.cs     mask CRUD, selection, undo capture pattern
 │   └─ MainWindow.Export.cs    export flow, quality menu, progress/complete/error panel
 ├─ VideoMaskEditor       playback surface, live censor preview, immediate mask manipulation
 ├─ MaskInspector         selected-mask editor (name, style, strength, timing, px readout)
 ├─ MaskTimeline          one lane per mask under the seek bar; drag to trim/move custom ranges
 ├─ EditorSessionViewModel in-memory video/mask session
 └─ UndoRedoService       snapshot-based edit history

Core editing
 ├─ BlurRegion            normalized geometry, censor style, strength, timing, enabled state
 ├─ VideoCoordinateMapper display ↔ normalized ↔ decoded-pixel mapping
 └─ VideoMetadata         codec, timing, rotation, SAR, and display dimensions

Media services
 ├─ FfmpegLocator         bundled/PATH/override discovery
 ├─ FfprobeService        authoritative stream inspection
 ├─ PreviewProxyService   compatibility preview fallback
 ├─ FfmpegFilterGraphBuilder generated crop/blur/overlay chains
 ├─ IVideoEncoder         future encoder boundary
 ├─ HevcNvencEncoder      isolated NVIDIA quality options
 ├─ NvencCapabilityService compiled-encoder plus real initialization test
 └─ VideoExporter         safe arguments, audio policy, progress, cancellation
```

Adding H.264/AV1 NVENC, AMF, Quick Sync, or CPU encoders means implementing another `IVideoEncoder` and exposing it later; filter generation and execution do not need to move into the UI.

## Rotation and coordinate policy

ffprobe records coded dimensions, sample aspect ratio, and display-matrix/tag rotation. The editor stores masks in the orientation displayed to the user. Display dimensions and sample aspect ratio are rotated together for quarter-turn phone videos. FFmpeg's normal autorotation runs before the generated filter graph, so crop/overlay coordinates use those same display-oriented pixel dimensions; output rotation metadata is reset after pixels have been normalized. Compatibility previews are also autorotated and written with square pixels.

This policy avoids the common failure where a portrait preview looks correct but an exported mask lands in coded landscape coordinates.

## Export details

Each enabled mask is generated as a filter chain, not user-provided filter text:

1. Split the current video result.
2. Crop the mask's decoded-pixel rectangle.
3. Apply the mask's censor style:
   - **Blur** — strength-mapped `gblur` (sigma 8 / 16 / 28).
   - **Pixelate** — `scale` down by a strength-mapped factor (8 / 16 / 28, never below 2×2) with `flags=area`, then `scale` back to the crop size with `flags=neighbor`.
   - **Solid** — `drawbox` filling the crop with black.
4. Overlay the result at the original location.
5. For a custom range, enable the overlay with a generated `between(t,start,end)` expression. Custom ranges are always at least 0.1 s long.

Additional masks chain from the previous result. HEVC quality uses NVENC VBR/CQ-oriented settings rather than a large fixed bitrate. Resolution, timestamps/frame pacing, aspect ratio, duration, metadata, and audio are preserved where the MP4 container permits. AAC fallback uses 192 kbps.

Paths are passed through .NET's structured process argument list. They are not interpolated into a shell command, so spaces, parentheses, apostrophes, and Unicode paths remain safe.

## Local data

Settings and logs live under `%LOCALAPPDATA%\BlurEditor`. The active log rotates at approximately 2 MB and keeps one previous file. Nothing is uploaded. Local paths and FFmpeg diagnostics are logged because they are necessary for troubleshooting.

## Known limitations in this first version

- The stage preview approximates each censor style with WPF effects (a `BlurEffect`, a blur-plus-checker for pixelate, a black fill for solid); it is not pixel-identical to FFmpeg's output. The exported effect is authoritative.
- Native preview depends on Windows Media Foundation. Inputs it cannot render trigger a local FFmpeg H.264/AAC proxy, which can take time for long or unusual files.
- Seeking is practical rather than sample/frame-authoring accurate. `Ctrl+Arrow` uses the probed average frame rate, and variable-frame-rate sources may land on the nearest decodable frame.
- HDR/10-bit sources are encoded as Main10 where detected, but the WPF preview is not a color-managed HDR reference monitor.
- Only rectangular blur masks and NVIDIA HEVC are user-facing. There is deliberately no CPU fallback yet.
- No project files or keyframing; the editing session lives in memory.

## Manual acceptance checklist

For a release candidate, exercise the workflow with at least one normal landscape MP4, one portrait phone video, one file carrying rotation metadata, and paths containing spaces and Unicode. Verify playback/seeking, multiple and timed masks, resize stability, exported location/timing/audio/resolution, cancellation cleanup, missing-FFmpeg messaging, missing-NVENC messaging, and preference persistence.

## Natural future extensions

The current boundaries support additional censor effects, feathering and shapes, face/object/text tracking, keyframes, alternative GPU/CPU encoders, trim controls, presets, annotations, screenshots, batch export, and optional project recovery. Those are intentionally outside this focused first version.
