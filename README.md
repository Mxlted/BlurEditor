# BlurEditor

BlurEditor is a Windows 11 app for hiding private details in a video. Draw a box over an email address or a face, choose how long to cover it, and export a new MP4. Your recording stays on your PC.

**[Download for Windows x64](https://github.com/Mxlted/BlurEditor/releases/latest)** · [Keyboard shortcuts](#keyboard-shortcuts) · [Build from source](#build-and-run)

![BlurEditor with masks over a camera ID and meeting point in a trail survey recording](docs/editor.png)

## Get started

Export uses NVIDIA’s hardware encoder (NVENC). You’ll need an NVIDIA GPU and driver that support HEVC, also called H.265.

1. **Extract the app.** The **self-contained** ZIP includes .NET. Choose the smaller **framework-dependent** ZIP if you already have the .NET 10 Desktop Runtime (x64).
2. **Add FFmpeg.** Put `ffmpeg.exe` and `ffprobe.exe` from a Windows build with `hevc_nvenc` in the extracted `tools\ffmpeg` folder. If you already have FFmpeg, choose its folder in **Settings → Media tools**. BlurEditor also checks your Windows `PATH`. [FFmpeg downloads](https://ffmpeg.org/download.html#build-windows)
3. **Open your recording.** Run `BlurEditor.exe` and drop a video onto the window. The welcome screen also lists your last eight videos. **Clear list** removes them from that history.

## Edit a clip

**Draw a mask.** Drag a rectangle over the detail you want to hide. Choose **Blur** to soften it, **Pixelate** to break it into blocks, or **Redact** to cover it with a solid color. Adjust the strength or color in **Properties**. Drag inside the mask to move it or pull a handle to resize it.

**Set when it appears.** A new mask covers the entire video. If an email address appears from 12 to 16 seconds, choose **Custom time range** and enter `12` for **Start** and `16` for **End**. You can also drag the ends of its timeline bar, or press `I` and `O` during playback. The mask covers every frame that’s on screen in that time. For a detail that moves, draw a separate timed mask at each location. Outside a mask’s time range, dragging across it draws a new one, so click it first if you want to move it.

**Trim or cut.** Drag the handles at the ends of the video track to shorten the clip. To remove a section in the middle, press `C` at each end, select the piece between the cuts, and press `Delete`. Press `Delete` again on that piece to restore it. Cuts land on whole frames, and **Output length** shows how much video you’ll keep. Mask times still refer to the original recording.

**Review and export.** Press `P` to hide the mask outlines, then press `Space` to play. Press `B` to edit again. **Export** lets you choose a destination. **Quick export** saves beside the original. For example, `clip.mp4` becomes `clip_blurred.mp4`, with a number added if that name is taken. Masks and cuts live in the current session. If you close BlurEditor or open another video before exporting them, it asks first.

## Export details

| Output | What to expect |
| --- | --- |
| **Picture** | The HEVC MP4 keeps the source resolution and displayed orientation, including rotated phone footage. Sources above 8 bits export as 10-bit HEVC (Main10). |
| **Audio** | BlurEditor copies the first audio track when the clip is uncut and the codec is compatible with MP4. Otherwise it encodes the audio as AAC at 96 kbps per channel, which is 192 kbps for stereo. Choose **Remove audio** for a silent video. |
| **Metadata** | Exports omit source tags such as title, location, and comments, along with chapters. To keep supported metadata, clear **Omit source tags and chapters** in the Export menu or Settings. Trimmed or cut clips never include chapters, because the times would no longer fit. |
| **Existing files** | If you approve replacing an MP4, BlurEditor finishes encoding before it replaces the file. Cancelling or failing the export preserves the previous copy. |

If Windows can’t play a recording directly, BlurEditor makes a temporary H.264 preview. It does the same where Windows would show a different picture than the export: files with multiple video tracks, mirrored or upside-down videos, `.ts`, `.mts`, `.mpg` and `.wmv` recordings, and some `.avi`, cropped and edited files. With an FFmpeg older than 6.1, many HEVC videos need it too. Final encoding uses the original footage. For HDR material, check the color in the exported file.

During an export, the taskbar button shows the progress and your PC won’t go to sleep.

If **Export** is disabled, check that a mask is enabled or you’ve removed some footage, and that **Output length** is above zero. The status bar shows **NVIDIA HEVC ready** when the encoder is available. You can find settings and diagnostic logs in `%LOCALAPPDATA%\BlurEditor`.

## Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+O` | Open a video |
| `Space` | Play or pause |
| `Left` / `Right` | Seek one second. Hold `Shift` for five seconds or `Ctrl` for about one frame |
| `Home` / `End` | Go to the start or end |
| `P` / `B` | Toggle preview / return to editing masks |
| `Shift` + drag | Draw a new mask over an existing one |
| `I` / `O` | Set the selected mask’s start or end to the current playback position. After its end, `I` makes it last until the end of the video. Before its start, `O` makes it begin at zero |
| `C` | Split the clip at the current position |
| `[` / `]` | Trim the start or end to the current position |
| `Delete` / `Backspace` | Remove or restore the selected clip segment. With no segment selected, delete the selected mask |
| `Ctrl+D` / `F2` | Duplicate / rename the selected mask |
| `Ctrl+Shift+Arrow` | Move the selected mask by one source pixel |
| `Tab` / `Shift+Tab` | Select the next or previous mask when the video or mask list has focus |
| `Escape` | Cancel a drag or clear the selection |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo. `Ctrl+Shift+Z` also redoes an edit |
| `Ctrl+C` | Copy the current timecode |
| `Ctrl+E` or `Ctrl+S` | Export as… |
| `Ctrl+Shift+E` | Quick export beside the source |

## Build and run

BlurEditor is a .NET 10 WPF app. With the .NET 10 SDK installed on Windows, run these commands from the repository root in PowerShell. The last command runs the console test suite. [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
dotnet build BlurEditor.slnx
dotnet run --project src\BlurEditor\BlurEditor.csproj
dotnet run --project tests\BlurEditor.LogicTests\BlurEditor.LogicTests.csproj
```

<details>
<summary>Publish and check a Windows x64 build</summary>

```powershell
# Framework-dependent
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained false -o publish\win-x64

# Self-contained
dotnet publish src\BlurEditor\BlurEditor.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64-self-contained
```

To bundle your own FFmpeg build, place both executables and any required DLLs in `src\BlurEditor\tools\ffmpeg\` before publishing.

For a release check, open a landscape clip and a rotated phone recording. Try all three mask styles, a timed mask, and a cut. Scrub the preview, resize the window, then export and check mask position, audio, and output length. Check that the timed mask starts and ends on the same frames as in the preview. Also check cancellation, saving over an existing file, and the setup message when FFmpeg or NVENC is unavailable.

</details>
