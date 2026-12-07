# BlurEditor

Blur, pixelate, or cover private details in a video on Windows 11. Draw a rectangle, set when it appears, and export an HEVC MP4 using your NVIDIA GPU. Your recordings stay on your PC.

**[Download BlurEditor for Windows x64](https://github.com/Mxlted/BlurEditor/releases/latest)** · [Keyboard shortcuts](#keyboard-shortcuts) · [Build from source](#build-and-run)

![BlurEditor with masks over a camera ID and meeting point in a trail survey recording](docs/editor.png)

## Get started

1. Download and extract the **self-contained** ZIP, then run `BlurEditor.exe`. The smaller **framework-dependent** ZIP is for PCs with the .NET 10 Desktop Runtime (x64) installed.
2. Supply `ffmpeg.exe` and `ffprobe.exe` from a Windows build with `hevc_nvenc`. Place them in the extracted `tools\ffmpeg` folder, add them to `PATH`, or choose their folder in **Settings → Media tools**. If detection fails, **Media settings** opens the folder field directly. [FFmpeg Windows builds](https://ffmpeg.org/download.html#build-windows)
3. Drop a video into the window. Drag over a detail, choose **Blur**, **Pixelate**, or **Redact**, then press **P** to review the result with editing guides hidden.
4. Choose **Export** to save an MP4, or press **Ctrl+Shift+E** to save beside the original. Quick export adds a number when the name is taken. Export requires an NVIDIA GPU and driver with HEVC encoding support.

## Editing reference

<details>
<summary>Playback, masks, timeline, and export behavior</summary>

- Native .NET 10 WPF application with Windows 11 styling, per-monitor DPI awareness, dark/light/system themes (System follows a live Windows light/dark switch, title bar included), and no browser runtime.
- The opening screen accepts dropped videos, opens a file picker, and lists recent videos with their folders. `Ctrl+O` and a video path passed to the EXE also open a recording.
- The editing workspace groups source details with the picture, mask properties beside it, and transport and trim controls on the timeline. Named track buttons select even a very short mask range. The source clock stays beside the seek slider and **Output length** shows the result of trims and cuts.
- **Preview** (`P`) shows active mask effects with the editing guides hidden and locks pointer edits on the picture. Playback, seeking and timed effects work in this view. Press `P` again or choose **Edit masks** (`B`) to resume drawing with the same selection. Undo and Redo are available from the toolbar and keyboard.
- Large aspect-correct preview with playback, scrubbing, seeking, timestamps, and keyboard controls. A compact speed menu offers 0.5×, 1×, 1.5× and 2× review playback without changing exports. Windows may mute preview audio at speeds other than 1×; use 1× to check sound.
- Scrubbing the playhead slider or timeline ruler pauses playback temporarily and resumes it when released. The playhead follows the pointer immediately while decoder requests are combined at up to 30 updates per second; release always sends the final position. The slider also supports keyboard and accessibility input.
- BlurEditor uses the first video track after skipping cover art and thumbnails. Files with multiple video streams open through a local H.264 preview of that track, so masks are drawn against the same frames used for export. Files Windows cannot play directly use the same fallback. Each window reuses its own previews and removes them on close. Abandoned previews older than seven days are swept when the media tools initialize.
- Always-ready rectangular mask tool with multiple masks, selection, move, eight resize handles, delete, duplicate, and entire-video or custom timing. Each row in the mask list has a checkbox for including that mask in preview and export. Toggling it is undoable.
- Three censor styles per mask: **Blur** (`gblur`), **Pixelate** (area downscale + nearest-neighbour upscale), and **Redact** (fully opaque solid color). Blur and Pixelate have Low / Medium / High presets or Custom strength (1–100 %) with a slider or typed value. New masks capture the video color at the point and moment you start drawing and use it for Redact (black if the frame is unavailable). Redact has Black / White / Gray presets, a custom hex color field (`#RRGGBB` or `#RGB`), and **Use drawn color** to restore that original sample, with a color swatch and undo/redo. Moving, resizing, duplicating, or recoloring a mask retains its original sample. Masks without a captured sample show a disabled option with an explanation. Sampling uses the displayed video frame, including a preview proxy when active; it excludes mask overlays and is not an HDR reference color measurement.
- Live preview on the stage: blur scales with the displayed video and uses padded edges to prevent the original image showing through an alpha fade. Previews sample the picture at its fitted position on the stage, including its letterbox or pillarbox offset. Pixelate shows actual sampled blocks using the export's block grid, refreshed up to 30 times per second. All effects use export-aligned pixel coverage; custom-range masks only render while the playhead is inside their range. The inspector shows the blur radius or pixel grid and the exported pixel position/size.
- Editable mask names (auto-named "Blur 1", "Blur 2", …; `F2` or double-click to rename) and a mask inspector with a pixel position/size readout. Start/End accept `hh:mm:ss.fff`, `m:ss` or bare seconds; entering one bound pushes the other so the range stays at least 0.1 s.
- Multi-lane mask timeline under the transport: one lane per mask, drag handles on the selected lane to trim or move a custom range (handles snap to the playhead when close; `Shift` snaps to whole seconds instead), click the ruler to seek. Clicking a lane selects its mask; handles appear (and drags are accepted) only on the selected lane. Ruler labels read `m:ss`, with tenths on very short clips.
- Trim and cut the video itself from the clip strip above the mask lanes: drag the white handles at either end to trim the start/end (or press `[` / `]` at the playhead), press `C` (or the ✂ button) to cut at the playhead, click the piece between two cuts to select it and press `Delete` to remove that chunk entirely (press `Delete` again to restore it). Removed parts are hatched; playback skips them and stops at the trimmed end; the duration readout shows the output length. Trim handles never stop within 0.1 s of a cut, and a removed part stays a restorable segment even after a trim edge moves away from it. Trim/cut edits are undoable and can be reset with one button.
- The welcome screen and the dropdown beside **Open** show the last eight videos. **Clear list** on the welcome screen or **Clear recent videos** in the dropdown clears the saved list.
- The Export menu offers Export as…, Quick export, quality, audio removal, and **Omit source tags and chapters**. The last three preferences are saved locally. Source tags and chapters are omitted by default. Clear the option in the menu or Settings to retain supported metadata. An enabled mask or a trim/cut that keeps something makes a clip eligible for export.
- The window title shows the open file. Opening or reopening a video asks before discarding masks, trim/cuts or history.
- Normalized mask coordinates independent of window size and DPI. Letterbox/pillarbox space cannot create a mask.
- Whole-edit undo/redo for mask creation, deletion, duplication, move, resize, nudge, rename, style, strength, redaction color, timing, and enable changes — whether made on the stage, in the inspector, or by dragging in the timeline — plus every trim, cut, segment delete/restore and reset. A drag creates one history entry rather than one entry per mouse move. Escape discards uncommitted strength, color, and timing text.
- FFmpeg/ffprobe discovery from a bundled folder or PATH, plus an optional settings override.
- Startup and pre-export validation that `hevc_nvenc` exists and can actually initialize on the installed NVIDIA GPU/driver.
- HEVC NVENC quality profiles, machine-readable progress, responsive cancellation, incomplete-file cleanup, MP4 fast-start (`hvc1`-tagged for QuickTime/iOS), audio stream copy where safe, AAC fallback, and optional audio removal. Sources deeper than 8 bits are encoded as Main10 without being truncated to 8-bit in the filter graph.
- Save As replaces an approved destination only after encoding succeeds. Quick Export (`Ctrl+Shift+E`) numbers collisions, including simultaneous exports from different windows.
- Inline completion/error states, Open Video, Show in Folder, and expandable diagnostics.
- Lightweight local settings and rotating local logs.

</details>

## Requirements

- Windows 11 (Windows 10 may work but is not a target).
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build. A framework-dependent build needs the .NET 10 Desktop Runtime on the destination machine; a self-contained publish does not.
- `ffmpeg.exe` and `ffprobe.exe` from a Windows FFmpeg build that includes `hevc_nvenc`.
- An NVIDIA GPU with HEVC NVENC support and a sufficiently current NVIDIA display driver.

BlurEditor does not silently fall back to a CPU encoder. If the encoder is missing or cannot initialize, the app explains that export is unavailable and exposes the local FFmpeg details.

## FFmpeg discovery

A saved folder override takes precedence. With the folder field empty, BlurEditor searches these locations in order.

1. `tools\ffmpeg` beside `BlurEditor.exe`
2. `ffmpeg` beside `BlurEditor.exe`
3. The application directory
4. Windows `PATH`

For a bundled distribution, place both files here before publishing:

```text
src\BlurEditor\tools\ffmpeg\ffmpeg.exe
src\BlurEditor\tools\ffmpeg\ffprobe.exe
```

Build and publish copy both executables and any adjacent shared-build DLLs in that source folder to `tools\ffmpeg` beside the app. The GitHub downloads include the folder and its setup instructions. Supply the FFmpeg binaries separately.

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

The suite covers track selection, frame stepping, coordinate mapping, timed filter graphs, color and bit depth, export arguments, output replacement and concurrent naming, trim/cut invariants, undo ordering and session snapshots. GitHub Actions builds, runs the suite and publishes the framework-dependent app on a Windows runner.

## Release builds

Framework-dependent, single-file Windows x64 publish:

```powershell
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64
```

Self-contained Windows x64 publish (larger, no separately installed .NET runtime required):

```powershell
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64-self-contained
```

You can also add the FFmpeg files to the published `tools\ffmpeg` folder after building.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+O` | Open video |
| `Ctrl+E` or `Ctrl+S` | Export as… |
| `Ctrl+Shift+E` | Quick export beside the source, using a collision-safe name |
| `Space` | Play / pause |
| `Left` / `Right` | Seek about 1 second |
| `Shift+Left` / `Shift+Right` | Seek about 5 seconds |
| `Ctrl+Left` / `Ctrl+Right` | Seek about one frame using the probed average rate (also the frame-step transport buttons either side of Play) |
| `Home` / `End` | Seek to start / end (also the ⏮ / ⏭ transport buttons) |
| `B` | Switch to Edit masks and focus the video canvas |
| `P` | Toggle between editing masks and reviewing the picture with guides hidden |
| `Shift`+drag on the video | Draw a new mask even on top of an existing one (a plain drag inside a mask moves it) |
| `Delete` / `Backspace` | Delete the selected clip segment (or restore it if already removed); otherwise delete the selected mask |
| `Escape` | Cancel an in-progress stage drag (the mask snaps back); otherwise deselect mask / clip segment |
| `C` | Cut the clip at the playhead |
| `[` / `]` | Set the clip's trim start / end to the playhead |
| `Ctrl+Z` | Undo |
| `Ctrl+Y` or `Ctrl+Shift+Z` | Redo |
| `I` / `O` | Set selected mask start / end to the playhead |
| `Ctrl+D` | Duplicate selected mask (new id, "… copy" name) |
| `Ctrl+C` | Copy the current timecode |
| `F2` | Rename the selected mask (focuses the inspector name box; double-clicking a mask does the same) |
| `Ctrl+Shift+Arrows` | Nudge the selected mask by one source pixel (one undo entry per press) |
| `Tab` / `Shift+Tab` | Cycle through masks — only while keyboard focus is on the video stage or the mask list; elsewhere `Tab` moves focus normally |

Editing shortcuts do not fire while a text or combo field has focus. A button reached with `Tab` keeps `Space` (a button you just clicked does not — `Space` still plays/pauses), a focused check box or style segment keeps `Space` and the arrow keys, a focused slider keeps the arrow keys and `Home`/`End`, and an open dropdown keeps `Space`/`Escape`. While an export runs only the playback keys and `Ctrl+C` work (`Ctrl+O`/`Ctrl+E`/`Ctrl+S`/`Ctrl+Shift+E` show a status message instead); editing shortcuts are also ignored during a live drag. `[` / `]` are the physical US-layout bracket keys. The mouse wheel over the seek slider nudges by 0.1 s. `Alt` combinations are always left to Windows.

## Architecture

The code is intentionally separated along growth boundaries without introducing a large framework:

```text
UI (MainWindow, SettingsWindow)
 ├─ MainWindow.xaml.cs    composition root: wiring, lifecycle, settings, recent files, keyboard routing
 │   ├─ MainWindow.Playback.cs  MediaElement control, seek, tick timer, transport
 │   ├─ MainWindow.Masks.cs     mask CRUD, selection, undo capture pattern
 │   ├─ MainWindow.Export.cs    export flow, quality menu, progress/complete/error panel
 │   └─ MainWindow.Clip.cs      trim/cut commands, playback skipping, export-worthiness
 ├─ VideoMaskEditor       playback surface, live censor preview, immediate mask manipulation
 ├─ MaskInspector         selected-mask editor (name, style, strength, timing, px readout)
 ├─ MaskTimeline          clip strip (trim handles, cut markers, removable segments) + one lane per mask; drag to trim/move custom ranges
 ├─ EditorSessionViewModel in-memory video/mask session
 └─ UndoRedoService       snapshot-based edit history

Core editing
 ├─ BlurRegion            normalized geometry, censor style, strength, timing, enabled state
 ├─ ClipEdit              whole-video trim/cut model (segments, kept ranges, playback skipping)
 ├─ CensorStrength        the one strength → sigma / block-size / preview-radius mapping
 ├─ VideoCoordinateMapper display ↔ normalized ↔ decoded-pixel mapping
 └─ VideoMetadata         codec, timing, rotation, SAR, and display dimensions

Media services
 ├─ FfmpegLocator         bundled/PATH/override discovery
 ├─ FfmpegProcess         shared child-process runner (kill on cancel, retrying deletes)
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

BlurEditor generates the FFmpeg filters for each enabled mask. Solid redaction fills the rectangle with the selected color. The exporter uses a direct `drawbox` for compatible 8-bit video. For full-range, high-bit-depth or differently tagged color matrices it overlays an opaque RGB swatch at the output bit depth. This keeps black masks black on full-range footage and preserves 10-bit precision in the surrounding image.

Blur and Pixelate have four steps.

1. Split the current video result.
2. Crop the mask's decoded-pixel rectangle with `exact=1` so odd frame edges are not rounded inward.
3. Apply the mask's censor style:
   - **Blur** — strength-mapped `gblur` (sigma 8 / 16 / 28; Custom maps 1–100 % to sigma ≈ 0.6 × percent, minimum 2).
   - **Pixelate** — `scale` down by a strength-mapped factor (8 / 16 / 28 or the same Custom percent mapping, minimum 1×1) with `flags=area`, then `scale` back to the crop size with `flags=neighbor`. Tiny masks can collapse to a single block instead of preserving a forced 2×2 grid.
4. Overlay the result at the original location.

Blur and Pixelate use `overlay` with `format=auto` to retain precision for Main10 encoding. Additional masks chain from the previous result. Custom mask ranges use `between(t,start,end)` on the source clock with a minimum length of 0.1 s. After the masks are applied, the exporter trims each kept range, resets its timestamps and joins the ranges with `concat` when needed. Export progress uses the resulting output length.

Video exports use NVENC VBR/CQ and the `hvc1` tag. The exporter preserves source resolution, aspect ratio and frame pacing where the MP4 container permits. Compatible audio passes through on uncut clips. Trims, cuts and unknown or incompatible audio codecs use AAC at 192 kbps. **Remove audio** omits the audio track entirely.

**Source metadata.** The default export disables automatic copying of container and stream tags and omits chapters. This covers source title, artist, comment, location and named chapters. FFmpeg writes the technical fields used to play the MP4. Clearing **Omit source tags and chapters** enables normal FFmpeg metadata copying.

**Destination files.** FFmpeg receives paths as individual arguments and writes to a unique temporary file in the chosen output directory. After a successful encode, BlurEditor moves that file to its final name. A failed or cancelled replacement preserves the previous export. Closing during an export waits for cancellation and cleanup. Quick Export claims the first available numbered name when publishing, so simultaneous runs can finish independently.

## Local data

Settings and logs live under `%LOCALAPPDATA%\BlurEditor`. Settings are written atomically with enum values stored by name (older numeric files still load), and the FFmpeg override folder is validated before it is saved. The active log rotates at approximately 2 MB and keeps one previous file. Nothing is uploaded. Local paths and FFmpeg diagnostics are logged because they are necessary for troubleshooting.

## Known limitations in this first version

- The stage preview uses a padded WPF `BlurEffect`, sampled block bitmaps for Pixelate, and an opaque chosen color for Redact. It is not pixel-identical to FFmpeg: blur kernels, color conversion, proxy resolution, asynchronous seeks, and overlapping effect composition can differ. Pixelate preview refresh is capped at 30 fps and may cost more with many large masks. The exported effect is authoritative.
- Native preview depends on Windows Media Foundation. Inputs it cannot render trigger a local FFmpeg H.264/AAC proxy (square-pixel, 8-bit 4:2:0 so Media Foundation can always decode it), which can take time for long or unusual files.
- Seeking is practical rather than sample/frame-authoring accurate. `Ctrl+Arrow` uses the probed average frame rate, and variable-frame-rate sources may land on the nearest decodable frame.
- HDR/10-bit sources are encoded as Main10 where detected, but the WPF preview is not a color-managed HDR reference monitor.
- Only rectangular blur masks and NVIDIA HEVC are user-facing. There is deliberately no CPU fallback yet.
- No project files or keyframing; the editing session lives in memory.
- Trim/cut is a single-track, whole-video operation: segments can be removed but not reordered, and the source is decoded in full even when only a short part is kept. Playback skipping over removed parts uses the preview seek, so it can land a few frames early on keyframe-sparse files; the export is frame-accurate.

## Manual acceptance checklist

For a release candidate, exercise the workflow with at least one normal landscape MP4, one portrait phone video, one file carrying rotation metadata, and paths containing spaces and Unicode. Verify playback/seeking, multiple and timed masks, resize stability, exported location/timing/audio/resolution, cancellation cleanup, missing-FFmpeg messaging, missing-NVENC messaging, and preference persistence.

For masks, compare Low / High / Custom strength while resizing the window (the blur and pixelate previews must stay aligned with the picture when the stage is letterboxed); Shift-drag a second mask inside a whole-frame mask; test tiny masks and masks touching every frame edge; verify Pixelate changes its actual block grid during playback and seeking. Check black/white/custom redaction, invalid hex input, Escape, duplication, and color undo/redo. Confirm disabled masks disappear and custom timing still uses source time after trims/cuts.

For transport, scrub both the slider and ruler while playing and paused, including releasing outside the control and losing capture. Check the final position and pause/resume state. Tab to the playhead slider and test arrows, Page Up/Down and Home/End. Hold Ctrl or Shift when clicking the seek buttons to check frame and five-second steps. Test each preview speed, return to 1× to check audio, and confirm the export keeps its expected duration. Open a second file while a compatibility preview is being generated and verify the stage shows the new video.
