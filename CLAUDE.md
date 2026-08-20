# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

BlurEditor is a single-purpose Windows 11 WPF app (.NET 10, `net10.0-windows`): open a video, drag rectangular blur masks, export with NVIDIA `hevc_nvenc` via FFmpeg. Deliberately no NLE machinery, no cloud, no CPU encoder fallback. README.md is the authoritative feature/behavior reference; keep it in sync when behavior changes. IMPROVEMENTS.md is a historical changelog, not a spec.

Not a git repository (no `.git`). There is a `.scope/` index — the `code-navigation` skill (Scope CLI) is set up for this project.

## Commands

All from the repo root (PowerShell). Solution file is `BlurEditor.slnx` (new XML solution format).

```powershell
dotnet restore BlurEditor.slnx
dotnet build BlurEditor.slnx --configuration Debug
dotnet run --project src\BlurEditor\BlurEditor.csproj                 # launch app
dotnet run --project src\BlurEditor\BlurEditor.csproj -- "C:\path\video.mp4"   # open file at launch

# Tests — a plain console runner, NOT xunit/NUnit. `dotnet test` does nothing here.
dotnet run --project tests\BlurEditor.LogicTests\BlurEditor.LogicTests.csproj

# Release publish
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained true  -o publish\win-x64-self-contained
```

### Tests

`tests/BlurEditor.LogicTests/Program.cs` is a top-level-statements program with a `(Name, Action)` array of tests and tiny `Near/Equal/True/False/Contains` helpers; it exits 1 on any failure. There is no filter flag — to run a single test, temporarily comment out entries in the array (or add a name filter). Tests are dependency-free: they cover `VideoCoordinateMapper`, `FfmpegFilterGraphBuilder`, `VideoExporter.BuildArguments`, `OutputFilenameService`, and `BlurRegion` timing. Anything that touches WPF, ffmpeg, or NVENC is exercised only by the manual acceptance checklist in README.md. Add new pure-logic tests to the same array.

### FFmpeg binaries

`ffmpeg.exe`/`ffprobe.exe` are never committed or downloaded. For a bundled build, drop them in `src/BlurEditor/tools/ffmpeg/` (gitignored; only README.txt is copied to output). Discovery order: `tools\ffmpeg` beside EXE → `ffmpeg` beside EXE → app dir → PATH, plus a settings override (`FfmpegLocator`). The build needs an FFmpeg with `hevc_nvenc` and an NVIDIA GPU to actually export.

## Architecture

Three layers, no DI container or MVVM framework — `MainWindow.xaml.cs` (~1000 lines) is the composition root and wires everything by hand.

**UI** — `MainWindow`, `SettingsWindow`, `Controls/VideoMaskEditor` (the playback surface + mask hit-testing/drag/resize, `MediaElement`-based), `Themes/Controls.xaml` (all styling; `ThemeService` swaps dark/light/system).

**Editing core** (`Editing/`, `Models/`, `ViewModels/`)
- `BlurRegion` — `INotifyPropertyChanged` model; `Bounds` is a `NormalizedRect` (0..1 relative to the *displayed* video) and is auto-clamped on set. `Strength` (Low/Medium/High), `TimingMode` (EntireVideo/CustomRange), `Start`/`End`, `Enabled`.
- `EditorSessionViewModel` — `ObservableCollection<BlurRegion>`, selection, current time, loaded `VideoMetadata`. In-memory only; no project files.
- `UndoRedoService` — **snapshot-based**, not command-based. `EditorSnapshot.Capture` deep-clones all regions; `Record(before, after)` compares a string `Fingerprint` and drops no-op edits. MainWindow captures `before` at gesture start (mouse-down, combo change) and `after` at gesture end, so one drag = one history entry. When adding any new mask-mutating action, follow this capture-before/record-after pattern or it will be invisible to undo.
- `VideoCoordinateMapper` — static pure functions: display ↔ normalized ↔ decoded-pixel. Letterbox/pillarbox points are rejected (`TryDisplayToNormalized` returns false).

**Media services** (`Services/`)
- `FfprobeService` → `VideoMetadata` (coded dims, SAR, rotation, pixel format, duration, fps). `DisplayPixelWidth/Height` are already rotated for 90°/270° sources.
- `FfmpegFilterGraphBuilder` — generates the `-filter_complex` string: per enabled mask, `split → crop → gblur → overlay`, chained `[v1]`, `[v2]`… ending at `[vout]`; custom timing adds `:enable='between(t,start,end)'`. Strength → gblur sigma 8/16/28. Never accepts user filter text.
- `IVideoEncoder` / `HevcNvencEncoder` — the only encoder. Quality profiles map to NVENC preset/CQ/lookahead; Main10 if pixel format contains "10". New encoders (H.264 NVENC, AMF, QSV, CPU) are meant to be added as new `IVideoEncoder` implementations, not by branching in the exporter.
- `NvencCapabilityService` — checks `ffmpeg -encoders` *and* does a real 1-frame `lavfi` encode to confirm the driver can initialize. Run at startup and before export.
- `VideoExporter` — builds an argument list (always via `ProcessStartInfo.ArgumentList`, never a shell string — paths with spaces/quotes/Unicode must stay safe), parses `-progress` output, kills ffmpeg on cancel, deletes partial output on failure, copies audio when safe else AAC 192k.
- `PreviewProxyService` — when WPF/Media Foundation can't play the source, transcodes a temp H.264 proxy (autorotated, square pixels); deleted on app exit.
- `AppSettings`/`SettingsService`, `AppLogger` — `%LOCALAPPDATA%\BlurEditor`, log rotates at ~2 MB.

### Rotation / coordinate invariant (easy to break)

Masks are stored in **display orientation**. `VideoMetadata.DisplayPixelWidth/Height` swap width/height for quarter-turn rotation, the filter graph uses those display dims, and FFmpeg autorotation runs before the filter graph, then rotation metadata is reset. If you touch metadata, the mapper, or the filter builder, keep all three consistent and run the logic tests (`RotatedVideoMapping` guards this).

### Keyboard shortcuts

Handled centrally in `MainWindow.xaml.cs` `Window_PreviewKeyDown`; editing shortcuts are suppressed while a `TextBox`/`ComboBox` has focus. The full table lives in README.md — update both when adding one.
