using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;
using BlurEditor.ViewModels;

var tests = new (string Name, Action Run)[]
{
    ("same-aspect viewport fills container", SameAspectViewport),
    ("widescreen viewport letterboxes", WidescreenLetterbox),
    ("portrait viewport pillarboxes", PortraitPillarbox),
    ("normalized coordinates survive resize and DPI", ResizeAndDpi),
    ("letterbox points are rejected", LetterboxRejected),
    ("pixel mapping is accurate", PixelMapping),
    ("edge masks clamp to frame", EdgeMask),
    ("rotated video maps in display orientation", RotatedVideoMapping),
    ("probing and filtering use the same video track after artwork", SelectedVideoTrack),
    ("audio with only cover art is rejected", RejectArtworkOnly),
    ("unknown and low frame rates produce the correct seek step", FrameStepDuration),
    ("single filter contains crop blur and position", SingleFilter),
    ("timed multi-filter uses enable expression", TimedMultipleFilters),
    ("entire-video filter has no timing expression", EntireVideoFilter),
    ("export arguments preserve complex paths structurally", StructuredExportArguments),
    ("remove-audio export drops the audio stream", RemoveAudioExportArguments),
    ("filename suggestion uses blurred suffix", FilenameSuggestion),
    ("filename collisions increment safely", FilenameCollision),
    ("export omits source tags and chapters by default and can retain them", SourceMetadataPolicy),
    ("publishing a completed file honors the Save As replacement decision", SaveAsCollision),
    ("simultaneous quick exports never replace each other", ConcurrentQuickExports),
    ("concurrent settings saves publish complete snapshots and remove staging files", ConcurrentSettingsWrites),
    ("timing clamps to source duration", TimingClamps),
    ("zero-start entire-video range is valid", ZeroStartTiming),
    ("pixelate filter uses area downscale and neighbor upscale", PixelateFilter),
    ("solid filter fills with chosen colour", SolidFilter),
    ("solid overlays retain color range, bit depth and source timing", ColorAwareSolidFilter),
    ("pixelate tiny region reduces to a single block", PixelateTinyRegionClamps),
    ("pixel grid stays bounded and gets coarser with strength", PixelGridStrength),
    ("blur preview scales with the displayed video", BlurPreviewScale),
    ("solid colors parse and survive undo and duplication", SolidColorEditing),
    ("drawn color survives move recolor duplication and undo", DrawnColorPreserved),
    ("odd edge crops preserve coverage", OddEdgeCoverage),
    ("solid timing precedes trims and disabled masks are excluded", SolidTiming),
    ("custom strength maps percent to sigma", CustomBlurFilter),
    ("custom strength maps percent to pixelate factor", CustomPixelateFilter),
    ("fingerprint changes when custom strength changes", FingerprintTracksCustomStrength),
    ("custom strength clamps and survives clone", CustomStrengthClampsAndClones),
    ("clone with new id gets new id and copy name", CloneWithNewIdCopies),
    ("fingerprint changes when style or name changes", FingerprintTracksStyleAndName),
    ("clone preserves id", ClonePreservesId),
    ("bare timecode numbers are seconds not days", BareTimecodeIsSeconds),
    ("full timecodes still parse", FullTimecodeParses),
    ("clip edit: trim + cut + remove yields kept ranges", ClipKeptRanges),
    ("clip edit: restore splits a removed range and merge normalizes", ClipRestoreAndMerge),
    ("clip edit: trim clamps and respects minimum segment", ClipTrimClamps),
    ("clip edit: playback skip finds next kept time", ClipNextKeptTime),
    ("clip edit: clone and fingerprint track state", ClipCloneAndFingerprint),
    ("snapshot fingerprint tracks clip edits", SnapshotTracksClip),
    ("filter graph appends trim/concat chain for cuts", CutFilterGraph),
    ("filter graph with single trimmed range skips split", SingleTrimFilterGraph),
    ("filter graph with full range is pass-through", PassThroughFilterGraph),
    ("cut export re-encodes audio through atrim/concat", CutExportArguments),
    ("cut export without audio maps no audio", CutExportNoAudio),
    ("clip edit: removed range survives the trim moving away", ClipRemovedRangeSurvivesTrimMove),
    ("clip edit: restoring the visible part keeps the hidden remainder removed", ClipRestoreInsideTrimKeepsRemainder),
    ("clip edit: trim snaps away from a visible cut", ClipTrimSnapsAwayFromCut),
    ("clip edit: cut boundary rules", ClipCutRules),
    ("clip edit: removing everything empties the output", ClipRemoveEverything),
    ("clip edit: trim inside a removed range", ClipTrimInsideRemovedRange),
    ("timecode rejects absurd values and reads m:ss", TimecodeRejectsAbsurdValues),
    ("timecode formatting clamps and truncates", TimecodeFormatting),
    ("undo/redo ordering and redo clearing", UndoRedoOrdering),
    ("snapshot fingerprint is culture- and name-safe", FingerprintIsCultureAndNameSafe),
    ("session apply restores selection and keeps the clip instance", SessionApplyRestoresSelection),
    ("next free name reuses gaps", NextFreeNameReusesGaps),
    ("rotation variants swap dimensions and invert SAR", RotationVariants),
    ("pixel mapping edge cases", PixelMappingEdges),
    ("overlay keeps the source pixel format", OverlayKeepsPixelFormat),
    ("timed mask enable runs before the trim chain", TimedMaskRunsBeforeTrim),
    ("all masks disabled with a cut still trims", DisabledMasksWithCut),
    ("bit depth detection picks main10 for deep sources", BitDepthDetection),
    ("hvc1 tag and unknown audio codec re-encode", HvcTagAndUnknownAudio),
    ("command display quotes shell-sensitive arguments", CommandQuoting),
    ("preview activity tracks simultaneous changes beyond 64 masks", PreviewActivityBeyond64),
    ("preview activity handles timing, replacement and disabling", PreviewActivityChanges)
};

var failures = new List<string>();
foreach (var (name, run) in tests)
{
    try { run(); Console.WriteLine($"PASS  {name}"); }
    catch (Exception exception) { failures.Add($"FAIL  {name}: {exception.Message}"); Console.WriteLine(failures[^1]); }
}
Console.WriteLine($"{tests.Length - failures.Count}/{tests.Length} tests passed.");
if (failures.Count > 0) Environment.Exit(1);

static void PreviewActivityBeyond64()
{
    var regions = Enumerable.Range(0, 65).Select(_ => new BlurRegion()).ToList();
    foreach (var index in new[] { 0, 64 })
    {
        regions[index].TimingMode = MaskTimingMode.CustomRange;
        regions[index].SetRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
    }
    var activity = new MaskPreviewActivity();
    True(activity.Update(regions, TimeSpan.Zero));
    False(activity.Update(regions, TimeSpan.Zero));
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    False(activity.Update(regions, TimeSpan.FromSeconds(1.5)));
    True(activity.Update(regions, TimeSpan.FromSeconds(3)));
}

static void PreviewActivityChanges()
{
    var region = new BlurRegion { TimingMode = MaskTimingMode.CustomRange };
    region.SetRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
    True(MaskPreviewActivity.IsActive(region, TimeSpan.FromSeconds(1)));
    True(MaskPreviewActivity.IsActive(region, TimeSpan.FromSeconds(2)));
    False(MaskPreviewActivity.IsActive(region, TimeSpan.FromSeconds(2.01)));
    var activity = new MaskPreviewActivity();
    var regions = new List<BlurRegion> { region };
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    regions[0] = region.CloneWithNewId();
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    regions[0].Enabled = false;
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    False(activity.Update(regions, TimeSpan.FromSeconds(1)));
    regions[0].Enabled = true;
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    activity.Clear();
    True(activity.Update(regions, TimeSpan.FromSeconds(1)));
    regions.Clear();
    True(activity.Update(regions, TimeSpan.Zero));
}

static void SameAspectViewport()
{
    var value = VideoCoordinateMapper.CalculateViewport(1600, 900, 16d / 9d);
    Near(0, value.X); Near(0, value.Y); Near(1600, value.Width); Near(900, value.Height);
}

static void WidescreenLetterbox()
{
    var value = VideoCoordinateMapper.CalculateViewport(1000, 1000, 16d / 9d);
    Near(0, value.X); Near(218.75, value.Y); Near(1000, value.Width); Near(562.5, value.Height);
}

static void PortraitPillarbox()
{
    var value = VideoCoordinateMapper.CalculateViewport(1600, 900, 9d / 16d);
    Near(546.875, value.X); Near(0, value.Y); Near(506.25, value.Width); Near(900, value.Height);
}

static void ResizeAndDpi()
{
    var first = VideoCoordinateMapper.CalculateViewport(800, 450, 16d / 9d);
    var scaled = VideoCoordinateMapper.CalculateViewport(1200, 675, 16d / 9d);
    True(VideoCoordinateMapper.TryDisplayToNormalized(new DisplayPoint(200, 112.5), first, out var a));
    True(VideoCoordinateMapper.TryDisplayToNormalized(new DisplayPoint(300, 168.75), scaled, out var b));
    Near(.25, a.X); Near(.25, a.Y); Near(a.X, b.X); Near(a.Y, b.Y);
}

static void LetterboxRejected()
{
    var viewport = VideoCoordinateMapper.CalculateViewport(1000, 1000, 16d / 9d);
    False(VideoCoordinateMapper.TryDisplayToNormalized(new DisplayPoint(500, 50), viewport, out _));
    True(VideoCoordinateMapper.TryDisplayToNormalized(new DisplayPoint(500, 500), viewport, out _));
}

static void PixelMapping()
{
    var pixels = VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(.25, .25, .5, .5), 1920, 1080);
    Equal(new PixelRect(480, 270, 960, 540), pixels);
}

static void EdgeMask()
{
    var pixels = VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(.9, .9, .2, .2), 1920, 1080);
    Equal(1920, pixels.Right); Equal(1080, pixels.Bottom); Equal(1728, pixels.X); Equal(972, pixels.Y);
}

static void RotatedVideoMapping()
{
    var metadata = Metadata(1920, 1080) with { RotationDegrees = 90 };
    Equal(1080, metadata.DisplayPixelWidth); Equal(1920, metadata.DisplayPixelHeight);
    var pixels = VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(0, 0, .5, .5), metadata.DisplayPixelWidth, metadata.DisplayPixelHeight);
    Equal(new PixelRect(0, 0, 540, 960), pixels);
}

static void SingleFilter()
{
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) });
    Contains("crop=576:432:192:216", graph);
    Contains("gblur=sigma=28:steps=3", graph);
    Contains("overlay=192:216", graph);
    Contains("[vout]", graph);
}

static void TimedMultipleFilters()
{
    var first = Region(new NormalizedRect(0, 0, .25, .25));
    first.TimingMode = MaskTimingMode.CustomRange;
    first.Start = TimeSpan.FromSeconds(3.2);
    first.End = TimeSpan.FromSeconds(11.85);
    var second = Region(new NormalizedRect(.5, .5, .25, .25));
    second.Strength = BlurStrength.Medium;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { first, second });
    Contains("enable='between(t,3.2,11.85)'", graph);
    Contains("[v1]split=2", graph);
    Contains("gblur=sigma=16:steps=2", graph);
}

static void EntireVideoFilter()
{
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .1, .2, .2)) });
    False(graph.Contains("between(t", StringComparison.Ordinal));
}

static void StructuredExportArguments()
{
    const string input = @"C:\Videos\Résumé (final) 'copy'.mp4";
    const string output = @"D:\Exports\Résumé blurred (HEVC).mp4";
    var metadata = Metadata() with { Path = input, AudioCodec = "aac" };
    var request = new ExportRequest(input, output, metadata,
        new[] { Region(new NormalizedRect(.1, .1, .2, .2)) }, ExportQuality.High);
    var exporter = new VideoExporter(
        new FfmpegInstallation("ffmpeg.exe", "ffprobe.exe", false),
        new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
    var arguments = exporter.BuildArguments(request).ToList();
    Equal(input, arguments[arguments.IndexOf("-i") + 1]);
    Equal(output, arguments[^1]);
    Equal("hevc_nvenc", arguments[arguments.IndexOf("-c:v") + 1]);
    Equal("copy", arguments[arguments.IndexOf("-c:a") + 1]);
    Equal("pipe:1", arguments[arguments.IndexOf("-progress") + 1]);
}

static void RemoveAudioExportArguments()
{
    var metadata = Metadata() with { AudioCodec = "aac" };
    var request = new ExportRequest(@"C:\Videos\In.mp4", @"C:\Videos\Out.mp4", metadata,
        new[] { Region(new NormalizedRect(.1, .1, .2, .2)) }, ExportQuality.High, RemoveAudio: true);
    var exporter = new VideoExporter(
        new FfmpegInstallation("ffmpeg.exe", "ffprobe.exe", false),
        new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
    var arguments = exporter.BuildArguments(request).ToList();
    True(arguments.Contains("-an"));
    False(arguments.Contains("-c:a"));
    False(arguments.Contains("0:a:0?"));
}

static void FilenameSuggestion()
{
    var value = OutputFilenameService.SuggestedPath(@"C:\Videos\Video.mp4");
    Equal(@"C:\Videos\Video_blurred.mp4", value);
}

static void FilenameCollision()
{
    var directory = Path.Combine(Path.GetTempPath(), "BlurEditorLogicTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    try
    {
        var desired = Path.Combine(directory, "Video_blurred.mp4");
        File.WriteAllText(desired, string.Empty);
        var second = OutputFilenameService.UniquePath(desired);
        Equal(Path.Combine(directory, "Video_blurred_2.mp4"), second);
        File.WriteAllText(second, string.Empty);
        Equal(Path.Combine(directory, "Video_blurred_3.mp4"), OutputFilenameService.UniquePath(desired));
    }
    finally { Directory.Delete(directory, true); }
}

static void SourceMetadataPolicy()
{
    var oldSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
    True(oldSettings.OmitSourceMetadata);
    var request = new ExportRequest("in.mp4", "out.mp4", Metadata(), [], ExportQuality.High);
    var arguments = Exporter().BuildArguments(request).ToList();
    foreach (var option in new[] { "-map_metadata", "-map_metadata:s", "-map_chapters" })
    {
        True(arguments.Contains(option));
        Equal("-1", arguments[arguments.IndexOf(option) + 1]);
    }
    arguments = Exporter().BuildArguments(request with { OmitSourceMetadata = false }).ToList();
    Equal("0", arguments[arguments.IndexOf("-map_metadata") + 1]);
    False(arguments.Contains("-map_metadata:s"));
    False(arguments.Contains("-map_chapters"));
}

static void SaveAsCollision()
{
    var directory = Directory.CreateTempSubdirectory("BlurEditorTests-");
    try
    {
        var final = Path.Combine(directory.FullName, "chosen.mp4");
        var staging = Path.Combine(directory.FullName, "staging.mp4");
        File.WriteAllText(final, "original");
        File.WriteAllText(staging, "complete");
        try
        {
            OutputFilenameService.Commit(staging, final, OutputCollisionPolicy.Fail);
            throw new Exception("A file appeared after Save As and was overwritten.");
        }
        catch (IOException) { }
        Equal("original", File.ReadAllText(final));
        Equal(final, OutputFilenameService.Commit(staging, final, OutputCollisionPolicy.Replace));
        Equal("complete", File.ReadAllText(final));
        False(File.Exists(staging));
    }
    finally { directory.Delete(recursive: true); }
}

static void ConcurrentQuickExports()
{
    var directory = Directory.CreateTempSubdirectory("BlurEditorTests-");
    try
    {
        var final = Path.Combine(directory.FullName, "clip.mp4");
        File.WriteAllText(final, "original");
        var published = new string[8];
        Parallel.For(0, published.Length, i =>
        {
            var staging = Path.Combine(directory.FullName, $"staging{i}.mp4");
            File.WriteAllText(staging, $"export {i}");
            published[i] = OutputFilenameService.Commit(staging, final, OutputCollisionPolicy.Number);
        });
        Equal(published.Length, published.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (var i = 0; i < published.Length; i++) Equal($"export {i}", File.ReadAllText(published[i]));
        Equal("original", File.ReadAllText(final));
    }
    finally { directory.Delete(recursive: true); }
}

static void TimingClamps()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.TimingMode = MaskTimingMode.CustomRange;
    region.Start = TimeSpan.FromSeconds(8);
    region.End = TimeSpan.FromSeconds(4);
    region.NormalizeTiming(TimeSpan.FromSeconds(10));
    Equal(region.Start, region.End);
    region.End = TimeSpan.FromSeconds(99);
    region.NormalizeTiming(TimeSpan.FromSeconds(10));
    Equal(TimeSpan.FromSeconds(10), region.End);
}

static void ZeroStartTiming()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Start = TimeSpan.Zero;
    region.End = TimeSpan.Zero;
    region.NormalizeTiming(TimeSpan.FromSeconds(12));
    Equal(TimeSpan.Zero, region.Start);
    Equal(TimeSpan.FromSeconds(12), region.End);
    True(region.Start <= region.End);
}

static void PixelateFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Style = CensorStyle.Pixelate;
    region.Strength = BlurStrength.Medium;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("crop=576:432:192:216:exact=1,scale=36:27:flags=area,scale=576:432:flags=neighbor[blur0]", graph);
    False(graph.Contains("gblur", StringComparison.Ordinal));
}

static void ColorAwareSolidFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Style = CensorStyle.Solid;
    region.SolidColor = 0x319C6A;
    region.TimingMode = MaskTimingMode.CustomRange;
    region.SetRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)) };
    foreach (var (video, format) in new[]
    {
        (Metadata() with { ColorRange = "pc" }, "yuv420"),
        (Metadata() with { PixelFormat = "yuvj420p" }, "yuv420"),
        (Metadata() with { ColorSpace = "bt709" }, "yuv420"),
        (Metadata() with { PixelFormat = "yuv420p10le", ColorSpace = "bt709" }, "yuv420p10")
    })
    {
        var graph = new FfmpegFilterGraphBuilder().Build(video, new[] { region }, kept);
        Contains("trim=end_frame=1,crop=1:1:0:0:exact=1,format=rgba,lutrgb=r=49:g=156:b=106:a=255", graph);
        Contains("scale=576:432:flags=neighbor", graph);
        Contains($"overlay=192:216:format={format}:enable='between(t,2,4)'[vmask];[vmask]trim=1:5", graph);
    }
}

static void SolidFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Style = CensorStyle.Solid;
    region.SolidColor = 0x336699;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("drawbox=x=192:y=216:w=576:h=432:color=0x336699:t=fill[vout]", graph);
    False(graph.Contains("split", StringComparison.Ordinal));
    False(graph.Contains("overlay", StringComparison.Ordinal));
    False(graph.Contains("gblur", StringComparison.Ordinal));

    // Unsampled colour defaults to black.
    region.SolidColor = 0;
    graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("color=0x000000:t=fill", graph);
}

static void PixelateTinyRegionClamps()
{
    var region = Region(new NormalizedRect(0, 0, 10d / 1920d, 10d / 1080d));
    region.Style = CensorStyle.Pixelate;
    region.Strength = BlurStrength.High;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("scale=1:1:flags=area,scale=10:10:flags=neighbor", graph);
}

static void PixelGridStrength()
{
    foreach (var size in new[] { (1, 1), (2, 87), (10, 10), (576, 432), (3840, 2160) })
    {
        var previous = size;
        for (var percent = 1; percent <= 100; percent++)
        {
            var grid = CensorStrength.PixelGrid(size.Item1, size.Item2, BlurStrength.Custom, percent);
            True(grid.Width >= 1 && grid.Height >= 1);
            True(grid.Width <= previous.Item1 && grid.Height <= previous.Item2);
            previous = grid;
        }
    }
}

static void BlurPreviewScale()
{
    var full = CensorStrength.PreviewBlurRadius(BlurStrength.High, 50, 1);
    Near(full / 2, CensorStrength.PreviewBlurRadius(BlurStrength.High, 50, .5));
    Near(100, CensorStrength.PreviewBlurRadius(BlurStrength.Custom, 100, 10));
    Near(0, CensorStrength.PreviewBlurRadius(BlurStrength.High, 50, double.NaN));
}

static void SolidColorEditing()
{
    True(MaskColor.TryParse(" #aBc ", out var color)); Equal(0xAABBCCu, color);
    True(MaskColor.TryParse("336699", out color)); Equal(0x336699u, color);
    foreach (var bad in new[] { "", "#12", "#GG0000", "#FF112233", "red", "-12345" }) False(MaskColor.TryParse(bad, out _));
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var history = new UndoRedoService();
    var before = EditorSnapshot.Capture(new[] { region }, region.Id, Clip());
    region.SolidColor = 0xFF336699;
    Equal("#336699", MaskColor.Format(region.SolidColor));
    Equal(region.SolidColor, region.CloneWithNewId().SolidColor);
    history.Record(before, EditorSnapshot.Capture(new[] { region }, region.Id, Clip()));
    Equal(0u, history.Undo()!.Regions[0].SolidColor);
    Equal(0x336699u, history.Redo()!.Regions[0].SolidColor);
}

static void DrawnColorPreserved()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var clip = Clip();
    var missing = EditorSnapshot.Capture(new[] { region }, region.Id, clip);
    True(region.DrawStartColor is null);
    region.DrawStartColor = 0;
    var black = EditorSnapshot.Capture(new[] { region }, region.Id, clip);
    True(missing.Fingerprint != black.Fingerprint);
    region.DrawStartColor = 0xFF336699;
    Equal(0x336699u, region.DrawStartColor!.Value);
    region.SolidColor = region.DrawStartColor.Value;
    region.Bounds = new NormalizedRect(.5, .5, .2, .2);
    region.SolidColor = 0xFFFFFF;
    Equal(0x336699u, region.DrawStartColor.Value);
    Equal(region.DrawStartColor.Value, region.Clone().DrawStartColor!.Value);
    Equal(region.DrawStartColor.Value, region.CloneWithNewId().DrawStartColor!.Value);
    var history = new UndoRedoService();
    var before = EditorSnapshot.Capture(new[] { region }, region.Id, clip);
    region.SolidColor = region.DrawStartColor.Value;
    history.Record(before, EditorSnapshot.Capture(new[] { region }, region.Id, clip));
    var undone = history.Undo()!.Regions[0];
    Equal(0xFFFFFFu, undone.SolidColor);
    Equal(0x336699u, undone.DrawStartColor!.Value);
    var redone = history.Redo()!.Regions[0];
    Equal(0x336699u, redone.SolidColor);
    Equal(0x336699u, redone.DrawStartColor!.Value);
    redone.Style = CensorStyle.Solid;
    Contains("color=0x336699:t=fill", new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { redone }));
}

static void OddEdgeCoverage()
{
    var region = Region(new NormalizedRect(.99, .99, .01, .01));
    var metadata = Metadata(1919, 1079);
    var pixels = VideoCoordinateMapper.NormalizedToPixels(region.Bounds, 1919, 1079);
    Equal(1919, pixels.Right); Equal(1079, pixels.Bottom);
    Contains($"crop={pixels.Width}:{pixels.Height}:{pixels.X}:{pixels.Y}:exact=1", new FfmpegFilterGraphBuilder().Build(metadata, new[] { region }));
}

static void SolidTiming()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Style = CensorStyle.Solid;
    region.TimingMode = MaskTimingMode.CustomRange;
    region.SetRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
    var ranges = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)) };
    var builder = new FfmpegFilterGraphBuilder();
    var graph = builder.Build(Metadata(), new[] { region }, ranges);
    Contains("t=fill:enable='between(t,1,3)'[vmask]", graph);
    True(graph.IndexOf("enable", StringComparison.Ordinal) < graph.IndexOf("trim=", StringComparison.Ordinal));
    region.Enabled = false;
    False(builder.Build(Metadata(), new[] { region }, ranges).Contains("drawbox", StringComparison.Ordinal));
}

static void CustomBlurFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Strength = BlurStrength.Custom;
    region.CustomStrength = 50;   // factor = round(50 * 0.6) = 30
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("gblur=sigma=30:steps=3", graph);

    region.CustomStrength = 10;   // factor 6, light blur keeps 2 steps
    graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("gblur=sigma=6:steps=2", graph);

    region.CustomStrength = 1;    // floor: factor never below 2
    graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("gblur=sigma=2:steps=2", graph);
}

static void CustomPixelateFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));   // crop 576x432
    region.Style = CensorStyle.Pixelate;
    region.Strength = BlurStrength.Custom;
    region.CustomStrength = 100;  // factor 60
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("scale=9:7:flags=area,scale=576:432:flags=neighbor", graph);
}

static void FingerprintTracksCustomStrength()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Strength = BlurStrength.Custom;
    var before = EditorSnapshot.Capture(new[] { region }, region.Id, Clip()).Fingerprint;
    region.CustomStrength = 77;
    var after = EditorSnapshot.Capture(new[] { region }, region.Id, Clip()).Fingerprint;
    True(before != after);
}

static void CustomStrengthClampsAndClones()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.CustomStrength = 250;
    Equal(100, region.CustomStrength);
    region.CustomStrength = 0;
    Equal(1, region.CustomStrength);
    region.CustomStrength = 63;
    Equal(63, region.Clone().CustomStrength);
    Equal(63, region.CloneWithNewId().CustomStrength);
}

static void CloneWithNewIdCopies()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Style = CensorStyle.Solid;
    region.SolidColor = 0xABCDEF;
    region.TimingMode = MaskTimingMode.CustomRange;
    region.Start = TimeSpan.FromSeconds(1);
    region.End = TimeSpan.FromSeconds(5);
    var copy = region.CloneWithNewId();
    True(copy.Id != region.Id);
    Equal("Blur 1 copy", copy.Name);
    Equal(region.Bounds, copy.Bounds);
    Equal(region.Style, copy.Style);
    Equal(region.Strength, copy.Strength);
    Equal(region.SolidColor, copy.SolidColor);
    Equal(region.TimingMode, copy.TimingMode);
    Equal(region.Start, copy.Start);
    Equal(region.End, copy.End);
    Equal(region.Enabled, copy.Enabled);
}

static void FingerprintTracksStyleAndName()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var original = EditorSnapshot.Capture(new[] { region }, region.Id, Clip()).Fingerprint;
    region.Style = CensorStyle.Pixelate;
    var afterStyle = EditorSnapshot.Capture(new[] { region }, region.Id, Clip()).Fingerprint;
    True(original != afterStyle);
    region.Name = "Face";
    var afterName = EditorSnapshot.Capture(new[] { region }, region.Id, Clip()).Fingerprint;
    True(afterStyle != afterName);
}

static void ClonePreservesId()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Style = CensorStyle.Pixelate;
    var clone = region.Clone();
    Equal(region.Id, clone.Id);
    Equal(region.Name, clone.Name);
    Equal(region.Style, clone.Style);
}

static void BareTimecodeIsSeconds()
{
    True(Timecode.TryParse("5", out var five));
    Equal(TimeSpan.FromSeconds(5), five);
    True(Timecode.TryParse(" 3.25 ", out var fraction));
    Equal(TimeSpan.FromSeconds(3.25), fraction);
    False(Timecode.TryParse("later", out _));
    False(Timecode.TryParse("-2", out _));
}

static void FullTimecodeParses()
{
    True(Timecode.TryParse("00:00:03.200", out var parsed));
    Equal(TimeSpan.FromMilliseconds(3200), parsed);
    Equal("00:00:03.200", Timecode.Format(parsed));
    True(Timecode.TryParse("01:02:03", out var hours));
    Equal(new TimeSpan(1, 2, 3), hours);
}

static ClipEdit Clip(double seconds = 20)
{
    var clip = new ClipEdit();
    clip.Reset(TimeSpan.FromSeconds(seconds));
    return clip;
}

static void ClipKeptRanges()
{
    var clip = Clip();
    False(clip.HasEdits);
    True(clip.SetTrimStart(TimeSpan.FromSeconds(2)));
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(18)));
    True(clip.AddCut(TimeSpan.FromSeconds(5)));
    True(clip.AddCut(TimeSpan.FromSeconds(9)));
    False(clip.AddCut(TimeSpan.FromSeconds(9.05)));   // too close to an existing cut
    False(clip.AddCut(TimeSpan.FromSeconds(1)));      // outside the trim range
    var segments = clip.Segments();
    Equal(3, segments.Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(9)), segments[1].Range);
    True(clip.RemoveSegment(segments[1].Range));
    AssertSegmentsAgree(clip);
    True(clip.HasEdits);
    True(clip.Segments()[1].IsRemoved);
    var kept = clip.KeptRanges();
    Equal(2, kept.Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), kept[0]);
    Equal(new TimeRange(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(18)), kept[1]);
    Near(12, clip.OutputDuration.TotalSeconds);
    Equal(TimeSpan.FromSeconds(18), clip.LastKeptTime);
    True(clip.SegmentAt(TimeSpan.FromSeconds(7))!.IsRemoved);
    False(clip.SegmentAt(TimeSpan.FromSeconds(18))!.IsRemoved);   // exactly at the trim end belongs to the last segment
}

static void ClipRestoreAndMerge()
{
    var clip = Clip();
    clip.AddCut(TimeSpan.FromSeconds(4));
    clip.AddCut(TimeSpan.FromSeconds(8));
    clip.AddCut(TimeSpan.FromSeconds(12));
    var segments = clip.Segments();
    clip.RemoveSegment(segments[1].Range);
    clip.RemoveSegment(segments[2].Range);
    AssertSegmentsAgree(clip);
    Equal(1, clip.Removed.Count);   // adjacent removals merge into 4-12
    Equal(new TimeRange(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(12)), clip.Removed[0]);
    True(clip.RestoreSegment(segments[1].Range));
    AssertSegmentsAgree(clip);
    Equal(1, clip.Removed.Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(12)), clip.Removed[0]);
    False(clip.Segments()[1].IsRemoved);
    True(clip.Segments()[2].IsRemoved);
    False(clip.RestoreSegment(segments[0].Range));   // restoring a kept segment is a no-op
    Equal(2, clip.KeptRanges().Count);   // 0-8 and 12-20
}

static void ClipTrimClamps()
{
    var clip = Clip(10);
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(4)));
    True(clip.SetTrimStart(TimeSpan.FromSeconds(9)));   // clamps to end - 0.1
    Near(3.9, clip.TrimStart.TotalSeconds);
    True(clip.SetTrimStart(TimeSpan.FromSeconds(-5)));   // clamps to zero
    Equal(TimeSpan.Zero, clip.TrimStart);
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(99)));
    Equal(TimeSpan.FromSeconds(10), clip.TrimEnd);
    False(clip.HasEdits);
    clip.SetTrimStart(TimeSpan.FromSeconds(1));
    clip.AddCut(TimeSpan.FromSeconds(5));
    clip.RemoveSegment(clip.Segments()[1].Range);
    clip.SetTrimEnd(TimeSpan.FromSeconds(3));            // trim now ends before the removed range
    AssertSegmentsAgree(clip);
    Equal(1, clip.KeptRanges().Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), clip.KeptRanges()[0]);
}

static void ClipNextKeptTime()
{
    var clip = Clip();
    clip.SetTrimStart(TimeSpan.FromSeconds(2));
    clip.SetTrimEnd(TimeSpan.FromSeconds(15));
    clip.AddCut(TimeSpan.FromSeconds(6));
    clip.AddCut(TimeSpan.FromSeconds(8));
    clip.RemoveSegment(new TimeRange(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(8)));
    AssertSegmentsAgree(clip);
    Equal(TimeSpan.FromSeconds(2), clip.NextKeptTime(TimeSpan.FromSeconds(0.5)));
    Equal(TimeSpan.FromSeconds(3), clip.NextKeptTime(TimeSpan.FromSeconds(3)));
    Equal(TimeSpan.FromSeconds(8), clip.NextKeptTime(TimeSpan.FromSeconds(7)));
    True(clip.NextKeptTime(TimeSpan.FromSeconds(15)) is null);
    True(clip.NextKeptTime(TimeSpan.FromSeconds(19)) is null);
    True(clip.IsKept(TimeSpan.FromSeconds(9)));
    False(clip.IsKept(TimeSpan.FromSeconds(7)));
}

static void ClipCloneAndFingerprint()
{
    var clip = Clip();
    var untouched = clip.Fingerprint;
    clip.SetTrimStart(TimeSpan.FromSeconds(1));
    True(clip.Fingerprint != untouched);
    clip.AddCut(TimeSpan.FromSeconds(5));
    var clone = clip.Clone();
    Equal(clip.Fingerprint, clone.Fingerprint);
    clone.RemoveSegment(clone.Segments()[0].Range);
    True(clip.Fingerprint != clone.Fingerprint);
    var raised = 0;
    clip.Changed += (_, _) => raised++;
    clip.CopyFrom(clone);
    Equal(1, raised);
    Equal(clone.Fingerprint, clip.Fingerprint);
    clip.CopyFrom(clone);   // identical state: no event
    Equal(1, raised);
}

static void SnapshotTracksClip()
{
    var clip = Clip();
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var before = EditorSnapshot.Capture([region], region.Id, clip);
    clip.SetTrimEnd(TimeSpan.FromSeconds(10));
    var after = EditorSnapshot.Capture([region], region.Id, clip);
    True(before.Fingerprint != after.Fingerprint);
    Equal(TimeSpan.FromSeconds(20), before.Clip.TrimEnd);   // snapshot is a deep copy
    var history = new UndoRedoService();
    history.Record(before, after);
    True(history.CanUndo);
}

static void CutFilterGraph()
{
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), new TimeRange(TimeSpan.FromSeconds(9.5), TimeSpan.FromSeconds(18)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) }, kept);
    Contains("overlay=192:216:format=auto[vmask]", graph);
    Contains("[vmask]split=2[seg0][seg1]", graph);
    Contains("[seg0]trim=2:5,setpts=PTS-STARTPTS[keep0]", graph);
    Contains("[seg1]trim=9.5:18,setpts=PTS-STARTPTS[keep1]", graph);
    Contains("[keep0][keep1]concat=n=2:v=1:a=0[vout]", graph);
    var audio = new FfmpegFilterGraphBuilder().BuildAudio(kept);
    Contains("[0:a:0]asplit=2[aseg0][aseg1]", audio);
    Contains("[aseg1]atrim=9.5:18,asetpts=PTS-STARTPTS[akeep1]", audio);
    Contains("[akeep0][akeep1]concat=n=2:v=0:a=1[aout]", audio);
    // No masks at all still produces a valid chain.
    var bare = new FfmpegFilterGraphBuilder().Build(Metadata(), Array.Empty<BlurRegion>(), kept);
    Contains("[0:0]null[vmask]", bare);
    Contains("[vout]", bare);
}

static void SingleTrimFilterGraph()
{
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(1.25), TimeSpan.FromSeconds(12)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) }, kept);
    Contains("[vmask]trim=1.25:12,setpts=PTS-STARTPTS[vout]", graph);
    False(graph.Contains("split=1"));
    False(graph.Contains("concat"));
}

static void PassThroughFilterGraph()
{
    var full = new[] { new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(20)) };
    True(FfmpegFilterGraphBuilder.IsPassThrough(full, TimeSpan.FromSeconds(20)));
    True(FfmpegFilterGraphBuilder.IsPassThrough(null, TimeSpan.FromSeconds(20)));
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) }, full);
    False(graph.Contains("trim"));
    Contains("overlay=192:216:format=auto[vout]", graph);
}

static void CutExportArguments()
{
    var metadata = Metadata() with { AudioCodec = "aac" };
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), new TimeRange(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(18)) };
    var request = new ExportRequest(@"C:\Videos\In.mp4", @"C:\Videos\Out.mp4", metadata,
        new[] { Region(new NormalizedRect(.1, .1, .2, .2)) }, ExportQuality.High, KeptRanges: kept);
    True(request.IsCut);
    Near(12, request.OutputDuration.TotalSeconds);
    var exporter = new VideoExporter(new FfmpegInstallation("ffmpeg.exe", "ffprobe.exe", false), new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
    var arguments = exporter.BuildArguments(request).ToList();
    Equal("[aout]", arguments[arguments.IndexOf("-map") + 3]);
    Equal("aac", arguments[arguments.IndexOf("-c:a") + 1]);
    False(arguments.Contains("0:a:0?"));
    Contains("[aout]", arguments[arguments.IndexOf("-filter_complex") + 1]);
    Contains("concat=n=2:v=1:a=0[vout]", arguments[arguments.IndexOf("-filter_complex") + 1]);
}

static void CutExportNoAudio()
{
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(18)) };
    var request = new ExportRequest(@"C:\Videos\In.mp4", @"C:\Videos\Out.mp4", Metadata(),
        Array.Empty<BlurRegion>(), ExportQuality.High, KeptRanges: kept);
    var exporter = new VideoExporter(new FfmpegInstallation("ffmpeg.exe", "ffprobe.exe", false), new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());
    var arguments = exporter.BuildArguments(request).ToList();
    False(arguments.Contains("[aout]"));
    False(arguments.Contains("-c:a"));
    True(arguments.Contains("0:a:0?"));   // optional map stays harmless for a silent source
    False(arguments[arguments.IndexOf("-filter_complex") + 1].Contains("atrim"));
}

static void ClipRemovedRangeSurvivesTrimMove()
{
    // Repro A: a removed range delimited by the trim edge (not a cut) must stay visible and restorable after the trim moves back.
    var clip = Clip();
    True(clip.SetTrimStart(TimeSpan.FromSeconds(2)));
    True(clip.AddCut(TimeSpan.FromSeconds(5)));
    True(clip.RemoveSegment(new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5))));
    AssertSegmentsAgree(clip);
    True(clip.SetTrimStart(TimeSpan.Zero));
    AssertSegmentsAgree(clip);
    var segments = clip.Segments();
    Equal(3, segments.Count);
    False(segments[0].IsRemoved);
    Equal(new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), segments[1].Range);
    True(segments[1].IsRemoved);
    False(segments[2].IsRemoved);
    True(clip.RestoreSegment(segments[1].Range));
    Equal(0, clip.Removed.Count);
    False(clip.HasEdits);
    AssertSegmentsAgree(clip);
}

static void ClipRestoreInsideTrimKeepsRemainder()
{
    // Repro B: restoring the visible part of a removed range leaves the hidden remainder removed.
    var clip = Clip();
    True(clip.AddCut(TimeSpan.FromSeconds(5)));
    True(clip.AddCut(TimeSpan.FromSeconds(10)));
    True(clip.RemoveSegment(new TimeRange(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10))));
    True(clip.SetTrimStart(TimeSpan.FromSeconds(7)));
    AssertSegmentsAgree(clip);
    True(clip.RestoreSegment(new TimeRange(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(10))));
    AssertSegmentsAgree(clip);
    True(clip.SetTrimStart(TimeSpan.Zero));
    AssertSegmentsAgree(clip);
    var removed = clip.Segments().Where(segment => segment.IsRemoved).ToList();
    Equal(1, removed.Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(7)), removed[0].Range);
    var kept = clip.KeptRanges();
    Equal(2, kept.Count);
    Equal(new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(5)), kept[0]);
    Equal(new TimeRange(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(20)), kept[1]);
}

static void ClipTrimSnapsAwayFromCut()
{
    var clip = Clip();
    True(clip.AddCut(TimeSpan.FromSeconds(5)));
    True(clip.SetTrimStart(TimeSpan.FromSeconds(4.93)));   // 70 ms before the cut: pushed back to a full minimum segment
    Near(4.9, clip.TrimStart.TotalSeconds);
    True(clip.SetTrimStart(TimeSpan.FromSeconds(4.98)));   // 20 ms before: lands on the cut, which stops being visible
    Near(5, clip.TrimStart.TotalSeconds);
    Equal(1, clip.Segments().Count);
    True(clip.SetTrimStart(TimeSpan.Zero));
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(5.07)));
    Near(5.1, clip.TrimEnd.TotalSeconds);
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(5.02)));
    Near(5, clip.TrimEnd.TotalSeconds);
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(8)));
    Equal(2, clip.Segments().Count);
    foreach (var segment in clip.Segments()) True(segment.Range.Length >= ClipEdit.MinimumSegment);
    AssertSegmentsAgree(clip);
}

static void ClipCutRules()
{
    var clip = Clip();
    False(clip.CanCutAt(TimeSpan.FromSeconds(0.05)));      // within MinimumSegment of the trim start
    True(clip.CanCutAt(TimeSpan.FromSeconds(0.1)));
    False(clip.CanCutAt(TimeSpan.FromSeconds(19.95)));
    True(clip.CanCutAt(TimeSpan.FromSeconds(19.9)));
    True(clip.AddCut(TimeSpan.FromSeconds(10)));
    False(clip.CanCutAt(TimeSpan.FromSeconds(10.05)));
    True(clip.CanCutAt(TimeSpan.FromSeconds(10.1)));
    True(clip.HasCuts);
    False(clip.HasEdits);                                   // cuts alone never change the output
    Equal(1, clip.KeptRanges().Count);
    Equal(2, clip.Segments().Count);
    AssertSegmentsAgree(clip);
    clip.Reset(TimeSpan.FromSeconds(20));
    False(clip.HasCuts);
    False(clip.HasEdits);
    Equal(1, clip.Segments().Count);
    False(new ClipEdit().CanCutAt(TimeSpan.FromSeconds(1)));   // no duration yet
}

static void ClipRemoveEverything()
{
    var clip = Clip();
    True(clip.AddCut(TimeSpan.FromSeconds(10)));
    foreach (var segment in clip.Segments()) True(clip.RemoveSegment(segment.Range));
    Equal(0, clip.KeptRanges().Count);
    Equal(TimeSpan.Zero, clip.OutputDuration);
    True(clip.NextKeptTime(TimeSpan.Zero) is null);
    True(clip.NextKeptTime(TimeSpan.FromSeconds(15)) is null);
    Equal(clip.TrimEnd, clip.LastKeptTime);
    True(clip.HasEdits);
    True(clip.Segments().All(segment => segment.IsRemoved));
    Equal(1, clip.Removed.Count);   // adjacent removals merge into one 0-20 range
    AssertSegmentsAgree(clip);
}

static void ClipTrimInsideRemovedRange()
{
    var clip = Clip();
    True(clip.AddCut(TimeSpan.FromSeconds(5)));
    True(clip.AddCut(TimeSpan.FromSeconds(10)));
    True(clip.RemoveSegment(new TimeRange(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10))));
    True(clip.SetTrimStart(TimeSpan.FromSeconds(7)));
    AssertSegmentsAgree(clip);
    Equal(1, clip.KeptRanges().Count);
    Equal(new TimeRange(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)), clip.KeptRanges()[0]);
    Equal(TimeSpan.FromSeconds(10), clip.NextKeptTime(TimeSpan.FromSeconds(7)));
    True(clip.Segments()[0].IsRemoved);                  // 7-10 still shows as removed
    True(clip.SetTrimEnd(TimeSpan.FromSeconds(8)));      // the trim now lies entirely inside the removed range
    AssertSegmentsAgree(clip);
    Equal(0, clip.KeptRanges().Count);
    Equal(TimeSpan.Zero, clip.OutputDuration);
    Equal(1, clip.Segments().Count);
    True(clip.Segments()[0].IsRemoved);
}

/// <summary>Merging the kept segments must reproduce KeptRanges() whatever the trim/cut/remove history.</summary>
static void AssertSegmentsAgree(ClipEdit clip)
{
    var merged = new List<TimeRange>();
    foreach (var segment in clip.Segments().Where(segment => !segment.IsRemoved))
    {
        if (merged.Count > 0 && (segment.Range.Start - merged[^1].End).Duration() < TimeSpan.FromMilliseconds(1))
            merged[^1] = new TimeRange(merged[^1].Start, segment.Range.End);
        else
            merged.Add(segment.Range);
    }
    var kept = clip.KeptRanges();
    Equal(kept.Count, merged.Count);
    for (var index = 0; index < kept.Count; index++)
    {
        Near(kept[index].Start.TotalSeconds, merged[index].Start.TotalSeconds, 0.002);
        Near(kept[index].End.TotalSeconds, merged[index].End.TotalSeconds, 0.002);
    }
}

static void TimecodeRejectsAbsurdValues()
{
    False(Timecode.TryParse("1e30", out _));
    False(Timecode.TryParse("Infinity", out _));
    False(Timecode.TryParse("-Infinity", out _));
    False(Timecode.TryParse("NaN", out _));
    False(Timecode.TryParse("99999:00:00", out _));
    False(Timecode.TryParse("1:75", out _));
    False(Timecode.TryParse(":30", out _));
    True(Timecode.TryParse("1:30", out var minutes));
    Equal(TimeSpan.FromSeconds(90), minutes);
    True(Timecode.TryParse("1:30.5", out var fraction));
    Equal(TimeSpan.FromSeconds(90.5), fraction);
    True(Timecode.TryParse("1e3", out var exponent));
    Equal(TimeSpan.FromSeconds(1000), exponent);
    False(Timecode.TryParse("", out var empty));
    Equal(TimeSpan.Zero, empty);
}

static void TimecodeFormatting()
{
    Equal("00:00:00.000", Timecode.Format(TimeSpan.FromSeconds(-5)));
    Equal("100:00:00.000", Timecode.Format(TimeSpan.FromHours(100)));
    Equal("00:00:01.999", Timecode.Format(TimeSpan.FromMilliseconds(1999.9)));   // truncates, never rounds up
    Equal("01:02:03.004", Timecode.Format(new TimeSpan(0, 1, 2, 3, 4)));
}

static void UndoRedoOrdering()
{
    var clip = Clip();
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var a = EditorSnapshot.Capture([region], region.Id, clip);
    region.Name = "Face";
    var b = EditorSnapshot.Capture([region], region.Id, clip);
    region.Enabled = false;
    var c = EditorSnapshot.Capture([region], region.Id, clip);
    var history = new UndoRedoService();
    history.Record(a, a);                 // a no-op edit is dropped
    False(history.CanUndo);
    history.Record(a, b);
    history.Record(b, c);
    True(history.CanUndo);
    False(history.CanRedo);
    Equal(b.Fingerprint, history.Undo()!.Fingerprint);
    Equal(a.Fingerprint, history.Undo()!.Fingerprint);
    False(history.CanUndo);
    True(history.CanRedo);
    True(history.Undo() is null);
    Equal(b.Fingerprint, history.Redo()!.Fingerprint);
    history.Record(b, c);                 // a fresh edit clears the redo stack
    False(history.CanRedo);
    True(history.Redo() is null);
    history.Clear();
    False(history.CanUndo);
}

static void FingerprintIsCultureAndNameSafe()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var clip = Clip();
    var plain = EditorSnapshot.Capture([region], region.Id, clip).Fingerprint;
    region.Name = "Blur 1:Pixelate";      // a name that mimics the old ':'-separated layout must not collide
    var tricky = EditorSnapshot.Capture([region], region.Id, clip).Fingerprint;
    True(plain != tricky);
    var culture = Thread.CurrentThread.CurrentCulture;
    try
    {
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        Equal(tricky, EditorSnapshot.Capture([region], region.Id, clip).Fingerprint);
    }
    finally { Thread.CurrentThread.CurrentCulture = culture; }
}

static void SessionApplyRestoresSelection()
{
    var session = new EditorSessionViewModel();
    session.Load(Metadata());
    var clip = session.Clip;
    var first = session.AddRegion(new NormalizedRect(.1, .1, .2, .2), BlurStrength.High);
    var second = session.AddRegion(new NormalizedRect(.5, .5, .2, .2), BlurStrength.Low);
    session.SelectedRegion = first;
    session.Clip.SetTrimEnd(TimeSpan.FromSeconds(10));
    var snapshot = session.Capture();
    session.RemoveSelected();
    second.Name = "Changed";
    session.Clip.Reset(TimeSpan.FromSeconds(20));
    var changes = 0;
    session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSessionViewModel.Regions)) changes++; };
    session.Apply(snapshot);
    Equal(2, session.Regions.Count);
    Equal(first.Id, session.SelectedRegion!.Id);
    False(ReferenceEquals(first, session.SelectedRegion));   // restored regions are fresh clones
    Equal("Blur 2", session.Regions[1].Name);
    True(ReferenceEquals(clip, session.Clip));               // the clip instance is updated in place
    Equal(TimeSpan.FromSeconds(10), session.Clip.TrimEnd);
    Equal(1, changes);                                       // one resubscription pass for the whole replace
    session.Regions[0].Enabled = false;                      // restored regions are observed again
    Equal(2, changes);
}

static void NextFreeNameReusesGaps()
{
    var session = new EditorSessionViewModel();
    session.Load(Metadata());
    session.AddRegion(new NormalizedRect(.1, .1, .2, .2), BlurStrength.High);
    var second = session.AddRegion(new NormalizedRect(.2, .2, .2, .2), BlurStrength.High);
    session.AddRegion(new NormalizedRect(.3, .3, .2, .2), BlurStrength.High);
    Equal("Blur 3", session.Regions[2].Name);
    session.SelectedRegion = second;
    session.RemoveSelected();
    Equal("Blur 2", session.NextFreeName());
    Equal("Blur 2", session.AddRegion(new NormalizedRect(.4, .4, .2, .2), BlurStrength.High).Name);
    session.Regions[0].Name = "blur 4";     // case-insensitive
    Equal("Blur 1", session.NextFreeName());
}

static void RotationVariants()
{
    var minus = Metadata(1920, 1080) with { RotationDegrees = -90 };
    True(minus.IsQuarterTurn);
    Equal(1080, minus.DisplayPixelWidth);
    Equal(1920, minus.DisplayPixelHeight);
    var twoSeventy = Metadata(1920, 1080) with { RotationDegrees = 270 };
    True(twoSeventy.IsQuarterTurn);
    Equal(1080, twoSeventy.DisplayPixelWidth);
    var flipped = Metadata(1920, 1080) with { RotationDegrees = 180 };
    False(flipped.IsQuarterTurn);
    Equal(1920, flipped.DisplayPixelWidth);
    Equal(1080, flipped.DisplayPixelHeight);
    var anamorphic = Metadata(1440, 1080) with { SampleAspectRatio = 4d / 3d };
    Near(16d / 9d, anamorphic.DisplayAspectRatio);
    var rotatedAnamorphic = anamorphic with { RotationDegrees = 90 };
    Near(3d / 4d, rotatedAnamorphic.DisplaySampleAspectRatio);   // SAR inverts with the frame
    Near(9d / 16d, rotatedAnamorphic.DisplayAspectRatio);
}

static void PixelMappingEdges()
{
    Equal(new PixelRect(0, 0, 1920, 1080), VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(0, 0, 1, 1), 1920, 1080));
    Equal(new PixelRect(0, 0, 1919, 1079), VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(0, 0, 1, 1), 1919, 1079));
    Equal(default, VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(.1, .1, .5, .5), 0, 1080));
    Equal(default, VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(.1, .1, .5, .5), 1920, -1));
    var tiny = VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(.5, .5, 0, 0), 1920, 1080);
    True(tiny.Width >= 2 && tiny.Height >= 2);
    var nan = VideoCoordinateMapper.NormalizedToPixels(new NormalizedRect(double.NaN, .5, .5, .5), 1920, 1080);
    Equal(0, nan.X);
}

static void OverlayKeepsPixelFormat()
{
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) });
    Contains("overlay=192:216:format=auto[vout]", graph);
    var timed = Region(new NormalizedRect(.1, .2, .3, .4));
    timed.TimingMode = MaskTimingMode.CustomRange;
    timed.Start = TimeSpan.FromSeconds(1);
    timed.End = TimeSpan.FromSeconds(2);
    graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { timed });
    Contains("overlay=192:216:format=auto:enable='between(t,1,2)'[vout]", graph);
}

static void TimedMaskRunsBeforeTrim()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.TimingMode = MaskTimingMode.CustomRange;
    region.Start = TimeSpan.FromSeconds(3);
    region.End = TimeSpan.FromSeconds(12);
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), new TimeRange(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(18)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region }, kept);
    var enableAt = graph.IndexOf("enable='between(t,3,12)'", StringComparison.Ordinal);
    var trimAt = graph.IndexOf("trim=", StringComparison.Ordinal);
    True(enableAt >= 0 && trimAt > enableAt);   // the mask keeps source time; the trim re-stamps afterwards
    Contains("format=auto:enable='between(t,3,12)'[vmask]", graph);
}

static void DisabledMasksWithCut()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Enabled = false;
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(18)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region }, kept);
    Contains("[0:0]null[vmask]", graph);
    Contains("[vmask]trim=2:18,setpts=PTS-STARTPTS[vout]", graph);
    False(graph.Contains("overlay", StringComparison.Ordinal));
}

static void BitDepthDetection()
{
    Equal(10, VideoMetadata.ParseBitDepth("yuv420p10le"));
    Equal(10, VideoMetadata.ParseBitDepth("p010le"));
    Equal(12, VideoMetadata.ParseBitDepth("yuv420p12le"));
    Equal(12, VideoMetadata.ParseBitDepth("yuv444p12le"));
    Equal(16, VideoMetadata.ParseBitDepth("gbrp16le"));
    Equal(16, VideoMetadata.ParseBitDepth("rgb48le"));
    Equal(16, VideoMetadata.ParseBitDepth("gray16be"));
    Equal(10, VideoMetadata.ParseBitDepth("y210le"));
    Equal(8, VideoMetadata.ParseBitDepth("yuv410p"));
    Equal(8, VideoMetadata.ParseBitDepth("yuv420p"));
    Equal(8, VideoMetadata.ParseBitDepth("yuvj420p"));
    Equal(8, VideoMetadata.ParseBitDepth("nv12"));
    Equal(8, VideoMetadata.ParseBitDepth("rgb24"));
    Equal(8, VideoMetadata.ParseBitDepth("unknown"));
    Equal(8, VideoMetadata.ParseBitDepth(null));
    True((Metadata() with { PixelFormat = "yuv444p10le" }).IsHighBitDepth);
    False((Metadata() with { PixelFormat = "yuvj420p" }).IsHighBitDepth);

    var encoder = new HevcNvencEncoder();
    foreach (var (format, pixFmt, profile) in new[] { ("yuv420p10le", "p010le", "main10"), ("yuv410p", "yuv420p", "main"), ("yuv420p12le", "p010le", "main10"), ("p010le", "p010le", "main10") })
    {
        var arguments = new List<string>();
        encoder.AddArguments(arguments, ExportQuality.High, Metadata() with { PixelFormat = format });
        Equal(pixFmt, arguments[arguments.IndexOf("-pix_fmt") + 1]);
        Equal(profile, arguments[arguments.IndexOf("-profile:v") + 1]);
    }
}

static void HvcTagAndUnknownAudio()
{
    var request = new ExportRequest(@"C:\Videos\In.mp4", @"C:\Videos\Out.mp4", Metadata() with { AudioCodec = "aac" },
        new[] { Region(new NormalizedRect(.1, .1, .2, .2)) }, ExportQuality.High);
    var arguments = Exporter().BuildArguments(request).ToList();
    Equal("hvc1", arguments[arguments.IndexOf("-tag:v") + 1]);
    True(arguments.IndexOf("-tag:v") > arguments.IndexOf("-c:v"));
    Equal("copy", arguments[arguments.IndexOf("-c:a") + 1]);

    // An audio stream whose codec ffprobe could not name is re-encoded rather than copied.
    var unknown = request with { Metadata = Metadata() with { HasAudio = true, AudioCodec = null } };
    arguments = Exporter().BuildArguments(unknown).ToList();
    Equal("aac", arguments[arguments.IndexOf("-c:a") + 1]);
    True(arguments.Contains("0:a:0?"));
    False(Metadata().HasAudio);
    Equal("AUDIO", (Metadata() with { HasAudio = true }).AudioLabel);
    Equal("AAC", (Metadata() with { AudioCodec = "aac" }).AudioLabel);
    Equal("NO AUDIO", Metadata().AudioLabel);
}

static void CommandQuoting()
{
    var command = VideoExporter.FormatCommand(@"C:\Tools\ffmpeg.exe",
        new[] { "-filter_complex", "[0:v:0]split=2[a][b];[b]gblur=sigma=8[c]", "-i", @"C:\My Videos\in.mp4", "-y", "plain", "" });
    True(command.StartsWith(@"C:\Tools\ffmpeg.exe -filter_complex ""[0:v:0]split=2[a][b];[b]gblur=sigma=8[c]"" -i ""C:\My Videos\in.mp4"" -y plain """"", StringComparison.Ordinal));
    Contains("\"say \\\"hi\\\" & run\"", VideoExporter.FormatCommand("x", new[] { "say \"hi\" & run" }));
    Contains("\"a'b\"", VideoExporter.FormatCommand("x", new[] { "a'b" }));
    Equal("x (y)", VideoExporter.FormatCommand("x", new[] { "(y)" }).Replace("\"", string.Empty));
    Contains("\"(y)\"", VideoExporter.FormatCommand("x", new[] { "(y)" }));
}

static VideoExporter Exporter() =>
    new(new FfmpegInstallation("ffmpeg.exe", "ffprobe.exe", false), new HevcNvencEncoder(), new FfmpegFilterGraphBuilder());

static void SelectedVideoTrack()
{
    var metadata = FfprobeService.ParseMetadata("clip.mkv", """
        {"streams":[
          {"index":0,"codec_type":"audio","codec_name":"aac"},
          {"index":1,"codec_type":"video","disposition":{"attached_pic":1}},
          {"index":2,"codec_type":"video","disposition":{"timed_thumbnails":1}},
          {"index":3,"codec_type":"video","width":640,"height":360,"duration":"5",
           "avg_frame_rate":"30000/1001","sample_aspect_ratio":"4:3"},
          {"index":4,"codec_type":"video","width":320,"height":200,"duration":"5"}]}
        """);
    Equal(3, metadata.VideoStreamIndex);
    True(metadata.HasMultipleVideoStreams);
    True(metadata.HasAudio);
    Equal(640, metadata.DisplayPixelWidth);
    Near(30000d / 1001, metadata.FrameRate);
    Near(4d / 3, metadata.SampleAspectRatio);
    var builder = new FfmpegFilterGraphBuilder();
    Contains("[0:3]null[vout]", builder.Build(metadata, []));
    Contains("[0:3]split=2", builder.Build(metadata, [Region(new NormalizedRect(.1, .2, .3, .4))]));
}

static void ConcurrentSettingsWrites()
{
    var directory = Directory.CreateTempSubdirectory("BlurEditor-settings-");
    var path = Path.Combine(directory.FullName, "settings.json");
    try
    {
        Parallel.For(0, 16, index => SettingsService.WriteSettings(new AppSettings
        {
            LastOpenDirectory = $"folder-{index}", LastExportDirectory = $"folder-{index}"
        }, path));
        using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var root = saved.RootElement;
        Equal(root.GetProperty("LastOpenDirectory").GetString(), root.GetProperty("LastExportDirectory").GetString());
        Equal(1, directory.GetFiles().Length);
    }
    finally { directory.Delete(recursive: true); }
}

static void RejectArtworkOnly()
{
    const string json = """
        {"streams":[{"index":0,"codec_type":"audio"},{"index":1,"codec_type":"video",
          "width":640,"height":640,"duration":"25","disposition":{"attached_pic":1}}]}
        """;
    try { FfprobeService.ParseMetadata("album.m4a", json); }
    catch (InvalidDataException error) when (error.Message.Contains("playable video")) { return; }
    throw new Exception("An audio file with only album art was accepted as video.");
}

static void FrameStepDuration()
{
    var unknown = FfprobeService.ParseMetadata("clip.mp4", """
        {"streams":[{"index":1,"codec_type":"video","width":640,"height":360,
          "avg_frame_rate":"0/0","r_frame_rate":"N/A","sample_aspect_ratio":"0:0"}],"format":{"duration":"8"}}
        """);
    False(unknown.HasMultipleVideoStreams);
    Equal(1d, unknown.SampleAspectRatio);
    Near(1d / 30, unknown.FrameDuration.TotalSeconds);
    Near(2, (unknown with { FrameRate = .5 }).FrameDuration.TotalSeconds);
}

static VideoMetadata Metadata(int width = 1920, int height = 1080) => new()
{
    Path = @"C:\sample.mp4", CodedWidth = width, CodedHeight = height,
    FrameRate = 30, Duration = TimeSpan.FromSeconds(20), PixelFormat = "yuv420p"
};

static BlurRegion Region(NormalizedRect bounds) => new()
{
    Name = "Blur 1", Bounds = bounds, Strength = BlurStrength.High,
    TimingMode = MaskTimingMode.EntireVideo, End = TimeSpan.FromSeconds(20)
};

static void Near(double expected, double actual, double tolerance = .0001)
{
    if (Math.Abs(expected - actual) > tolerance) throw new Exception($"Expected {expected}, got {actual}");
}
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
}
static void Contains(string expected, string actual)
{
    if (!actual.Contains(expected, StringComparison.Ordinal)) throw new Exception($"Expected '{expected}' in '{actual}'");
}
static void True(bool value) { if (!value) throw new Exception("Expected true"); }
static void False(bool value) { if (value) throw new Exception("Expected false"); }
