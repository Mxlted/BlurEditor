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
    ("the stage averages every point of a block", BlockAverages),
    ("the stage draws few enough points for large pixelated masks", PreviewPoints),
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
    ("turned, mirrored and cropped files are recognized", ProbePictureShape),
    ("the stage makes up for sideways pictures and filling", PlayerPictures),
    ("streams that cut off their left or top edge are recognized", InnerCrop),
    ("pixel mapping edge cases", PixelMappingEdges),
    ("overlay keeps the source pixel format", OverlayKeepsPixelFormat),
    ("timed mask enable runs before the trim chain", TimedMaskRunsBeforeTrim),
    ("all masks disabled with a cut still trims", DisabledMasksWithCut),
    ("bit depth detection picks main10 for deep sources", BitDepthDetection),
    ("hvc1 tag and unknown audio codec re-encode", HvcTagAndUnknownAudio),
    ("command display quotes shell-sensitive arguments", CommandQuoting),
    ("preview activity tracks simultaneous changes beyond 64 masks", PreviewActivityBeyond64),
    ("preview activity handles timing, replacement and disabling", PreviewActivityChanges),
    ("a mask covers the frame already on screen where it starts", MaskCoversFrameOnScreen),
    ("cuts move to whole frames and never show a frame that was cut away", CutsAlignToFrames),
    ("cuts leave a long still frame on both sides", CutsInsideStillFrame),
    ("unmeasured edit points err towards hiding", UnmeasuredEditPoints),
    ("frame lookup handles reordered, hidden and undated packets", FrameLookup),
    ("probing puts late pictures and stream starts on FFmpeg's timeline", ProbeTimeline),
    ("formats that Windows plays on another timeline get a converted preview", ProbeMisleadingPlayback),
    ("MP4 edit lists give the player offset", EditListOffsets),
    ("a truncated MP4 edit list is reported, not misread", EditListDamaged),
    ("exports skip a long unused lead", ExportSkipsLead),
    ("silent exports of transport streams count from the picture", TransportStreamOrigin),
    ("audio bitrate follows channels and sample rate", AudioBitrate),
    ("cuts drop chapters and use a fine time base", CutChaptersAndTimeBase),
    ("encoder size limits are explained", FriendlySizeErrors),
    ("setting a start after the end opens a new range, and vice versa", RangeKeys),
    ("only masks in range or picked can be grabbed", StageGrabbing),
    ("export time left", ExportTimeLeft)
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
    Contains("enable='between(t,3.1506,11.852)'", graph);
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
        Contains($"overlay=192:216:format={format}:enable='between(t,1.9506,4.002)'[vmask];[vmask]trim=end=", graph);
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

static void BlockAverages()
{
    var random = new Random(5);
    foreach (var (columns, rows, perBlock) in new[] { (1, 1, 14), (3, 2, 4), (7, 5, 3), (1, 6, 2), (4, 4, 1) })
    {
        var points = new byte[columns * rows * perBlock * perBlock * 4 + 100];   // rented arrays are often longer
        random.NextBytes(points);
        var pixels = points.ToArray();
        PixelBlocks.Average(pixels, columns, rows, perBlock);
        for (var row = 0; row < rows; row++)
        for (var column = 0; column < columns; column++)
        for (var channel = 0; channel < 4; channel++)
        {
            var sum = 0d;
            for (var y = 0; y < perBlock; y++)
            for (var x = 0; x < perBlock; x++)
                sum += points[((row * perBlock + y) * columns * perBlock + column * perBlock + x) * 4 + channel];
            True(Math.Abs(sum / perBlock / perBlock - pixels[(row * columns + column) * 4 + channel]) <= .5);
        }
    }
}

static void PreviewPoints()
{
    Equal(8, CensorStrength.PreviewPointsPerBlock(320, 160, (40, 20)));      // every pixel of small blocks
    Equal(14, CensorStrength.PreviewPointsPerBlock(560, 308, (20, 11)));     // every second one of larger blocks
    Equal(27, CensorStrength.PreviewPointsPerBlock(40, 54, (1, 1)));         // by their real size
    Equal(2, CensorStrength.PreviewPointsPerBlock(1920, 1080, (240, 135)));  // a large mask
    Equal(2, CensorStrength.PreviewPointsPerBlock(2, 1, (1, 1)));
    foreach (var (width, height) in new[] { (10, 10), (1920, 1080), (3840, 2160), (8192, 8192) })
    foreach (var percent in new[] { 1, 13, 47, 100 })
    {
        var grid = CensorStrength.PixelGrid(width, height, BlurStrength.Custom, percent);
        var points = CensorStrength.PreviewPointsPerBlock(width, height, grid);
        True(points == 1 || points > 1 && grid.Width * points * grid.Height * points <= 200_000);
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
    Contains("t=fill:enable='between(t,0.9506,3.002)'[vmask]", graph);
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
    var timing = Measured((2, 2), (5, 5), (9.5, 9.5), (18, 18));
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { Region(new NormalizedRect(.1, .2, .3, .4)) }, kept, timing);
    Contains("overlay=192:216:format=auto[vmask]", graph);
    // One pass: which frames stay, and each one's source time minus everything removed before it.
    Contains("[vmask]trim=end=18.999,select='gte(t,1.999)*lt(t,4.999)+gte(t,9.499)*lt(t,17.999)'," +
        "setpts='if(N,round((T-clip(T-0,0,2)-clip(T-5,0,4.5))/TB),0)'[vout]", graph);
    var audio = new FfmpegFilterGraphBuilder().BuildAudio(Metadata(), kept, timing);
    Contains("[0:a:0]aresample=async=1:first_pts=0,asplit=2[aseg0][aseg1]", audio);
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
    Contains("setpts='if(N,round((T-clip(T-0,0,1.25))/TB),0)'[vout]", graph);
    // 1.25 s is halfway through the frame that starts at 1.2333, so picture and sound both start there.
    var timing = Measured((1.25, 37d / 30), (12, 12));
    graph = new FfmpegFilterGraphBuilder().Build(Metadata(), [], kept, timing);
    Contains("select='gte(t,1.232333)*lt(t,11.999)',setpts='if(N,round((T-clip(T-0,0,1.233333))/TB),0)'[vout]", graph);
    Equal("[0:a:0]aresample=async=1:first_pts=0,atrim=1.233333:12,asetpts=PTS-STARTPTS[aout]",
        new FfmpegFilterGraphBuilder().BuildAudio(Metadata(), kept, timing));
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
    Contains("select='gte(t,", arguments[arguments.IndexOf("-filter_complex") + 1]);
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

static void ProbePictureShape()
{
    static VideoMetadata Shape(string sideData, string more = "") =>
        FfprobeService.ParseMetadata("clip.mp4", ProbeOutput("mov,mp4,m4a,3gp,3g2,mj2", picture: $"\"coded_width\":640,\"coded_height\":384,{more}\"side_data_list\":[{sideData}],"));
    static string Matrix(int rotation, int a, int b, int c, int d) =>
        $$"""{"side_data_type":"Display Matrix","displaymatrix":"\n00000000: {{a * 65536,11}} {{b * 65536,11}} 0\n00000001: {{c * 65536,11}} {{d * 65536,11}} 0\n00000002: 0 0 1073741824\n","rotation":{{rotation}}}""";
    var phone = Shape(Matrix(-90, 0, 1, -1, 0));
    Equal(-90, phone.RotationDegrees);
    Equal("360 × 640", phone.ResolutionLabel);
    Equal(384, phone.FilledHeight);
    False(phone.IsMirrored || phone.IsCropped || phone.NeedsPreviewProxy);
    True(Shape(Matrix(180, -1, 0, 0, -1)).NeedsPreviewProxy);
    // FFprobe's angle alone would hide these: a vertical flip reads 0 and a horizontal one 180.
    True(Shape(Matrix(0, 1, 0, 0, -1)) is { IsMirrored: true, NeedsPreviewProxy: true });
    True(Shape(Matrix(180, -1, 0, 0, 1)) is { IsMirrored: true, NeedsPreviewProxy: true });
    True(Shape(Matrix(90, 0, 1, 1, 0)) is { IsMirrored: true, IsQuarterTurn: true, NeedsPreviewProxy: true });
    // FFmpeg cuts these edges off before the masks are applied, so they must not count.
    var cropped = Shape("""{"side_data_type":"Frame Cropping","crop_top":30,"crop_bottom":18,"crop_left":40,"crop_right":24}""");
    Equal("576 × 312", cropped.ResolutionLabel);
    True(cropped is { IsCropped: true, NeedsPreviewProxy: true });
    // FFmpeg ignores this tag, so the app must do so too.
    var tagged = Shape("", "\"tags\":{\"rotate\":\"90\"},");
    Equal("640 × 360", tagged.ResolutionLabel);
    False(tagged.NeedsPreviewProxy);
}

static void PlayerPictures()
{
    // What Windows' player reported for such files.
    var phone = Metadata(1920, 1080) with { RotationDegrees = -90, FilledWidth = 1920, FilledHeight = 1088 };
    Equal(new PlayerPicture(90, 1, 1), PlayerPicture.Find(phone, 1920, 1080));
    Equal(new PlayerPicture(90, 1, 1080d / 1088), PlayerPicture.Find(phone, 1920, 1088));
    Equal(new PlayerPicture(-90, 1, 1), PlayerPicture.Find(phone with { RotationDegrees = 90 }, 1920, 1080));
    var recording = Metadata(1366, 768) with { FilledWidth = 1376, FilledHeight = 768 };
    Equal(PlayerPicture.Upright, PlayerPicture.Find(recording, 1366, 768));
    Equal(new PlayerPicture(0, 1366d / 1376, 1), PlayerPicture.Find(recording, 1376, 768));
    var wide = Metadata(1440, 1080) with { SampleAspectRatio = 4d / 3, FilledWidth = 1440, FilledHeight = 1088 };
    Equal(PlayerPicture.Upright, PlayerPicture.Find(wide, 1920, 1080));
    Equal(PlayerPicture.Upright, PlayerPicture.Find(wide, 1440, 1080));   // AVI
    Equal(new PlayerPicture(0, 1, 1080d / 1088), PlayerPicture.Find(wide, 1920, 1088));
    Equal(PlayerPicture.Upright, PlayerPicture.Find(Metadata(720, 480) with { SampleAspectRatio = 32d / 27 }, 853, 480));
    // No safe explanation: sound without a picture, turned already, unknown filling, pixels of another shape, cropped by more than a block.
    True(PlayerPicture.Find(Metadata(), 0, 0) is null);
    True(PlayerPicture.Find(phone, 1080, 1920) is null);
    True(PlayerPicture.Find(Metadata(), 1920, 1088) is null);
    True(PlayerPicture.Find(Metadata(720, 480), 853, 480) is null);
    True(PlayerPicture.Find(Metadata(1216, 688) with { FilledWidth = 1280, FilledHeight = 720 }, 1280, 720) is null);
    // The size of a square picture does not show whether it was turned.
    True((Metadata(1080, 1080) with { RotationDegrees = -90 }).NeedsPreviewProxy);
}

static void InnerCrop()
{
    True(FfprobeService.StartsInCorner("crop_top=0\r\ncrop_left=0\r\n"));
    False(FfprobeService.StartsInCorner("crop_top=32\r\ncrop_left=0\r\n"));
    False(FfprobeService.StartsInCorner("crop_top=0\r\ncrop_left=16\r\n"));
    False(FfprobeService.StartsInCorner(string.Empty));   // FFprobe before 6.1, or a frame that cannot be decoded
    True((Metadata() with { IsCropped = true }).NeedsPreviewProxy);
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
    Contains("overlay=192:216:format=auto:enable='between(t,0.9506,2.002)'[vout]", graph);
}

static void TimedMaskRunsBeforeTrim()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.TimingMode = MaskTimingMode.CustomRange;
    region.Start = TimeSpan.FromSeconds(3);
    region.End = TimeSpan.FromSeconds(12);
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)), new TimeRange(TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(18)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region }, kept);
    var enableAt = graph.IndexOf("enable='between(t,2.9506,12.002)'", StringComparison.Ordinal);
    var trimAt = graph.IndexOf("trim=", StringComparison.Ordinal);
    True(enableAt >= 0 && trimAt > enableAt);   // the mask keeps source time; the cut re-stamps afterwards
    Contains("format=auto:enable='between(t,2.9506,12.002)'[vmask]", graph);
    // Up to the last frame, however long the container says the video is.
    region.End = TimeSpan.FromSeconds(20);
    Contains("format=auto:enable='gte(t,2.9506)'[vout]", new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region }));
}

static void DisabledMasksWithCut()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Enabled = false;
    var kept = new[] { new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(18)) };
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region }, kept);
    Contains("[0:0]null[vmask]", graph);
    Contains("[vmask]trim=end=", graph);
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

static void MaskCoversFrameOnScreen()
{
    // 29.97 fps: 2.000 s shows frame 59, which started at 1.9686 and stays until 2.0020.
    var frame = 59 * 1001d / 30000;
    var timing = Measured((2, frame));
    var start = timing.MaskStart(TimeSpan.FromSeconds(2)).TotalSeconds;
    True(start < frame && start > frame - 1001d / 30000);
    // A frame starting a moment later is already in the preview; the mask covers both.
    timing = new FrameTiming(TimeSpan.FromSeconds(1d / 30), new Dictionary<TimeSpan, FrameOnScreen>
        { [TimeSpan.FromSeconds(2)] = new(TimeSpan.FromSeconds(1.968), TimeSpan.FromSeconds(2.001)) });
    True(timing.MaskStart(TimeSpan.FromSeconds(2)) < TimeSpan.FromSeconds(1.968));
    Equal(TimeSpan.Zero, timing.MaskStart(TimeSpan.Zero));
}

static void CutsAlignToFrames()
{
    // 30 fps. Both cuts fall inside a frame: the frame on screen at a cut belongs to what follows it.
    var timing = Measured((2.01, 2), (5.02, 5));
    var piece = timing.Align([new TimeRange(TimeSpan.FromSeconds(2.01), TimeSpan.FromSeconds(5.02))], TimeSpan.FromSeconds(20))[0];
    Near(2, piece.Start.TotalSeconds);
    Near(5, piece.End.TotalSeconds);
    True(piece.FirstFrame < TimeSpan.FromSeconds(2) && piece.FirstFrame > TimeSpan.FromSeconds(1.99));
    True(piece.EndFrame < TimeSpan.FromSeconds(5) && piece.EndFrame > TimeSpan.FromSeconds(4.99));
    // The ends of the video need no frame: everything up to the edge stays.
    piece = timing.Align([new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(20))], TimeSpan.FromSeconds(20))[0];
    Equal(TimeSpan.Zero, piece.FirstFrame);
    True(piece.EndFrame is null);
    // A slow video's frame starts too far back to move the sound with it, but is still the first picture.
    piece = Measured((3, 2.9)).Align([new TimeRange(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20))], TimeSpan.FromSeconds(20))[0];
    Near(3, piece.Start.TotalSeconds);
    True(piece.FirstFrame < TimeSpan.FromSeconds(2.9));
}

static void CutsInsideStillFrame()
{
    // The picture has been still since 4 s. Cutting 5–6 s away must not remove it from the part before the cut.
    var pieces = Measured((5, 4), (6, 4)).Align(
        [new TimeRange(TimeSpan.Zero, TimeSpan.FromSeconds(5)), new TimeRange(TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(20))], TimeSpan.FromSeconds(20));
    True(pieces[0].EndFrame > TimeSpan.FromSeconds(4.9));
    True(pieces[1].FirstFrame < TimeSpan.FromSeconds(4));
    Near(5, pieces[0].End.TotalSeconds);
    Near(6, pieces[1].Start.TotalSeconds);
    // Both edges inside one short frame still leave that frame.
    var only = Measured((5.02, 5), (5.12, 5)).Align([new TimeRange(TimeSpan.FromSeconds(5.02), TimeSpan.FromSeconds(5.12))], TimeSpan.FromSeconds(20))[0];
    True(only.FirstFrame < TimeSpan.FromSeconds(5) && only.EndFrame > TimeSpan.FromSeconds(5));
    True(only.End > only.Start);
}

static void UnmeasuredEditPoints()
{
    var timing = new FrameTiming(TimeSpan.FromSeconds(1d / 60));
    var time = TimeSpan.FromSeconds(3);
    True(timing.MaskStart(time) < time - TimeSpan.FromSeconds(1d / 60));
    var pieces = timing.Align([new TimeRange(TimeSpan.Zero, time), new TimeRange(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(20))], TimeSpan.FromSeconds(20));
    True(pieces[0].EndFrame < time - TimeSpan.FromSeconds(1d / 60));   // whichever frame is on screen at the cut is dropped
    True(pieces[1].FirstFrame > TimeSpan.FromSeconds(3.99));           // and none from before the next piece appears
}

static void FrameLookup()
{
    // Decode order I P B B; times still include a container start of 1 s.
    const string packets = "1.000000,0.933333,K__\n1.100000,0.966667,___\n1.033333,1.000000,___\n1.066667,1.033333,___\n1.133333,1.133333,___\n";
    var (frame, settled) = FfprobeService.ParseFrame(packets, TimeSpan.FromSeconds(.05), TimeSpan.FromSeconds(1));
    True(settled);
    Near(.033333, frame!.Value.Earliest.TotalSeconds);
    Equal(frame.Value.Earliest, frame.Value.Latest);
    // Rounded frame times count as reached; a frame due within the preview's seek lead is the later candidate.
    (frame, _) = FfprobeService.ParseFrame(packets, TimeSpan.FromSeconds(.033), TimeSpan.FromSeconds(1));
    Near(.033333, frame!.Value.Earliest.TotalSeconds);
    (frame, _) = FfprobeService.ParseFrame(packets, TimeSpan.FromSeconds(.032), TimeSpan.FromSeconds(1));
    Near(0, frame!.Value.Earliest.TotalSeconds);
    Near(.033333, frame.Value.Latest.TotalSeconds);
    // Decoding has not moved past the time yet: a B-frame may still follow.
    (frame, settled) = FfprobeService.ParseFrame("0.000000,0.000000,K__\n0.100000,0.033333,___\n", TimeSpan.FromSeconds(.09), TimeSpan.Zero);
    True(frame is not null);
    False(settled);
    (frame, settled) = FfprobeService.ParseFrame("5.000000,5.000000,K__\n", TimeSpan.FromSeconds(4), TimeSpan.Zero);
    True(frame is null && !settled);
    // Hidden by an edit list, and no display time at all (AVI).
    (frame, _) = FfprobeService.ParseFrame("0.000000,0.000000,K__\n0.033333,0.033333,_D_\n0.066667,0.066667,___\n", TimeSpan.FromSeconds(.04), TimeSpan.Zero);
    Near(0, frame!.Value.Earliest.TotalSeconds);
    (frame, settled) = FfprobeService.ParseFrame("0.000000,0.000000,K__\nN/A,0.033333,___\n", TimeSpan.FromSeconds(.04), TimeSpan.Zero);
    True(frame is null && settled);
}

static void ProbeTimeline()
{
    // The sound starts first; the picture's own duration does not include the wait.
    var late = FfprobeService.ParseMetadata("clip.mp4", ProbeOutput("mov,mp4,m4a,3gp,3g2,mj2", videoStart: "0.500000"));
    Near(.5, late.VideoDelay.TotalSeconds);
    Near(8.5, late.Duration.TotalSeconds);
    Equal(26u, late.Mp4TrackId);
    Equal(1, late.AudioChannels);
    Equal(16000, late.AudioSampleRate);
    True(late.HasSeekIndex && late.SeeksExactly);
    // A transport stream starts at any time, and only the streams in use decide where zero is.
    var stream = FfprobeService.ParseMetadata("clip.ts", ProbeOutput("mpegts", start: "1.000000", videoStart: "1.823222", soundStart: "1.400000"));
    Near(1.4, stream.StartTime.TotalSeconds);
    Near(.423222, stream.VideoDelay.TotalSeconds);
    Equal(0u, stream.Mp4TrackId);
    False(stream.HasSeekIndex || stream.SeeksExactly);
}

static void ProbeMisleadingPlayback()
{
    static bool Converts(string container, int reordered = 0) =>
        FfprobeService.ParseMetadata("clip", ProbeOutput(container, reordered: reordered)).NeedsPreviewProxy;
    False(Converts("mov,mp4,m4a,3gp,3g2,mj2", 2));
    False(Converts("matroska,webm", 2));
    False(Converts("avi"));
    True(Converts("avi", 1));
    True(Converts("asf"));
    True(Converts("mpegts"));
    True(Converts("mpeg"));
}

static void EditListOffsets()
{
    // Usual for B-frames: playback starts 1024 ticks (of 15360 a second) into the media.
    using var usual = Mp4(EditListBox(0, (8000, 1024)));
    var edits = Mp4EditList.Read(usual, 2)!.Value;
    Near(1024d / 15360, edits.PlayerOffset.TotalSeconds);
    Equal(1, edits.EditCount);
    True(Mp4EditList.Read(usual, 1) is null);   // no edit list
    True(Mp4EditList.Read(usual, 3) is null);   // no such track
    // A late picture: 250 of the movie's 1000 ticks a second are empty.
    using var late = Mp4(EditListBox(1, (250, -1), (8000, 1024)));
    edits = Mp4EditList.Read(late, 2)!.Value;
    Near(.25, edits.EmptyTime.TotalSeconds);
    Near(-.25, edits.PlayerOffset.TotalSeconds);
    using var several = Mp4(EditListBox(0, (1000, 0), (2000, 46080)));
    Equal(2, Mp4EditList.Read(several, 2)!.Value.EditCount);
    using var other = new MemoryStream(new byte[64]);
    True(Mp4EditList.Read(other, 1) is null);
}

static void EditListDamaged()
{
    // Claims three entries, but the file ends after the first.
    var list = EditListBox(0, (8000, 1024));
    list[15] = 3;
    using var file = Mp4(list, editsLast: true);
    try { Mp4EditList.Read(file, 2); }
    catch (IOException) { return; }   // the probe carries on without an edit list
    throw new Exception("A truncated edit list was accepted.");
}

static void ExportSkipsLead()
{
    var video = Metadata() with { Duration = TimeSpan.FromMinutes(15), Container = "mov,mp4,m4a,3gp,3g2,mj2", AudioCodec = "aac" };
    var request = new ExportRequest(@"C:\In.mp4", @"C:\Out.mp4", video, [TimedRegion(601, 603)], ExportQuality.High,
        KeptRanges: [new TimeRange(TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(605))]);
    var timing = Measured((600, 600), (601, 601), (605, 605));
    var arguments = Exporter().BuildArguments(request, timing).ToList();
    Equal("589", arguments[arguments.IndexOf("-ss") + 1]);
    True(arguments.IndexOf("-ss") < arguments.IndexOf("-i"));
    var graph = arguments[arguments.IndexOf("-filter_complex") + 1];
    Contains("enable='between(t,11.999,14.002)'", graph);   // every time counts from where reading starts
    Contains("select='gte(t,10.999)*lt(t,15.999)',setpts='if(N,round((T-clip(T-0,0,11))/TB),0)'", graph);
    Contains("atrim=11:16", graph);
    False(Exporter().BuildArguments(request with { Metadata = video with { Container = "avi" } }, timing).Contains("-ss"));
    False(Exporter().BuildArguments(request with { KeptRanges = null }, timing).Contains("-ss"));
    False(Exporter().BuildArguments(request with { KeptRanges = [new TimeRange(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(605))] }).Contains("-ss"));
}

static void TransportStreamOrigin()
{
    var video = Metadata() with { Container = "mpegts", AudioCodec = "aac", VideoDelay = TimeSpan.FromSeconds(.4) };
    var request = new ExportRequest(@"C:\In.ts", @"C:\Out.mp4", video, [TimedRegion(3, 5)], ExportQuality.High);
    string Graph(ExportRequest export)
    {
        var arguments = Exporter().BuildArguments(export, Measured((3, 3))).ToList();
        return arguments[arguments.IndexOf("-filter_complex") + 1];
    }
    Contains("between(t,2.999,5.002)", Graph(request));
    Contains("between(t,2.599,4.602)", Graph(request with { RemoveAudio = true }));
    Contains("between(t,2.999,5.002)", Graph(request with { RemoveAudio = true, Metadata = video with { Container = "matroska,webm" } }));
}

static void AudioBitrate()
{
    static string Rate(int channels, int sampleRate) => FfmpegProcess.EncodeAac(Metadata() with { AudioChannels = channels, AudioSampleRate = sampleRate })[^1];
    Equal("192k", Rate(2, 48000));
    Equal("96k", Rate(1, 48000));
    Equal("40k", Rate(1, 16000));
    Equal("512k", Rate(8, 48000));
    Equal("192k", Rate(0, 0));   // unknown: assume stereo
}

static void CutChaptersAndTimeBase()
{
    var whole = new ExportRequest(@"C:\In.mp4", @"C:\Out.mp4", Metadata(), [Region(new NormalizedRect(.1, .1, .2, .2))], ExportQuality.High, OmitSourceMetadata: false);
    var arguments = Exporter().BuildArguments(whole).ToList();
    False(arguments.Contains("-map_chapters") || arguments.Contains("-enc_time_base:v"));
    arguments = Exporter().BuildArguments(whole with { KeptRanges = [new TimeRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5))] }).ToList();
    Equal("-1", arguments[arguments.IndexOf("-map_chapters") + 1]);
    Equal("0", arguments[arguments.IndexOf("-map_metadata") + 1]);
    Equal("1:120000", arguments[arguments.IndexOf("-enc_time_base:v") + 1]);
    True(Exporter().BuildArguments(whole with { Metadata = Metadata() with { IsVariableFrameRate = true } }).Contains("-enc_time_base:v"));
}

static void FriendlySizeErrors()
{
    Contains("smaller", VideoExporter.FriendlyExportError("[hevc_nvenc @ 0] Frame Dimension less than the minimum supported value.\nInvalid argument", 1));
    Contains("larger", VideoExporter.FriendlyExportError("[hevc_nvenc @ 0] Width 8200 exceeds 8192\nNo capable devices found", 1));
    Contains("driver", VideoExporter.FriendlyExportError("No capable devices found", 1));
}

static void RangeKeys()
{
    var duration = TimeSpan.FromSeconds(20);
    static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
    static void Expect(double start, double end, BlurRegion region)
    {
        Equal(MaskTimingMode.CustomRange, region.TimingMode);
        Near(start, region.Start.TotalSeconds);
        Near(end, region.End.TotalSeconds);
    }

    var region = TimedRegion(1, 3);
    region.StartAt(At(2), duration); Expect(2, 3, region);
    region.StartAt(At(10), duration); Expect(10, 20, region);   // the old range was over: start a new one
    region.EndAt(At(12), duration); Expect(10, 12, region);
    region.EndAt(At(4), duration); Expect(0, 4, region);
    region.StartAt(At(3.95), duration); Expect(3.95, 4.05, region);
    region.StartAt(At(4.05), duration); Expect(4.05, 20, region);
    region.StartAt(duration, duration); Expect(19.9, 20, region);
    region.EndAt(TimeSpan.Zero, duration); Expect(0, .1, region);

    // An entire-video mask covers everything, whatever range it had before.
    region = TimedRegion(5, 8);
    region.TimingMode = MaskTimingMode.EntireVideo;
    region.EndAt(At(7), duration); Expect(0, 7, region);
    region = TimedRegion(5, 8);
    region.TimingMode = MaskTimingMode.EntireVideo;
    region.StartAt(At(6), duration); Expect(6, 20, region);
    // A video shorter than the minimum range.
    region = TimedRegion(0, .05);
    region.StartAt(At(.02), At(.05)); Expect(0, .05, region);
    region.EndAt(At(.02), At(.05)); Expect(0, .05, region);
}

static void StageGrabbing()
{
    static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
    var grab = new StageGrab();
    True(grab.CanGrab(Region(new NormalizedRect(0, 0, .5, .5)), At(15)));   // entire video
    var mask = TimedRegion(1, 3);
    grab.Pick(mask, At(2));
    grab.Update(At(2.5));
    True(grab.CanGrab(mask, At(2.5)));
    // Moving on to draw the next mask: the previous one, still selected, stays where it is.
    grab.Update(At(3.5));
    False(grab.CanGrab(mask, At(3.5)));
    grab.Update(At(2));
    True(grab.CanGrab(mask, At(2)));
    // Picked outside its range (clicked, or duplicated there), it can be moved until its range has been visited and left.
    grab.Pick(mask, At(5));
    grab.Update(At(6));
    True(grab.CanGrab(mask, At(6)));
    False(grab.CanGrab(mask.CloneWithNewId(), At(6)));
    grab.Update(At(2));
    grab.Update(At(6));
    False(grab.CanGrab(mask, At(6)));
    grab.Pick(null, At(6));
    grab.Update(At(2));
}

static void ExportTimeLeft()
{
    Near(30, new ExportProgress(.25, TimeSpan.Zero, TimeSpan.FromSeconds(10)).Remaining!.Value.TotalSeconds);
    True(new ExportProgress(.25, TimeSpan.Zero, TimeSpan.FromSeconds(1)).Remaining is null);
    True(new ExportProgress(0, TimeSpan.Zero, TimeSpan.FromSeconds(10)).Remaining is null);
    Equal("0:42", Timecode.FormatShort(TimeSpan.FromSeconds(41.2)));
    Equal("1:00", Timecode.FormatShort(TimeSpan.FromSeconds(59.5)));
    Equal("1:02:05", Timecode.FormatShort(new TimeSpan(1, 2, 5)));
    Equal("0:00", Timecode.FormatShort(TimeSpan.FromSeconds(-1)));
}

static BlurRegion TimedRegion(double start, double end)
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.TimingMode = MaskTimingMode.CustomRange;
    region.SetRange(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end));
    return region;
}

/// <summary>Frame starts by edit point, as the export measures them.</summary>
static FrameTiming Measured(params (double Time, double Frame)[] frames) => new(TimeSpan.FromSeconds(1d / 30),
    frames.ToDictionary(item => TimeSpan.FromSeconds(item.Time), item => new FrameOnScreen(TimeSpan.FromSeconds(item.Frame), TimeSpan.FromSeconds(item.Frame))));

static string ProbeOutput(string container, string start = "0", string videoStart = "0", string soundStart = "0", int reordered = 0, string picture = "") => $$"""
    {"streams":[
      {"index":0,"id":"0x1a","codec_type":"video","codec_name":"h264","width":640,"height":360,{{picture}}"has_b_frames":{{reordered}},
       "avg_frame_rate":"30/1","r_frame_rate":"30/1","start_time":"{{videoStart}}","duration":"8.000000"},
      {"index":1,"codec_type":"audio","codec_name":"aac","channels":1,"sample_rate":"16000","start_time":"{{soundStart}}"}],
     "format":{"format_name":"{{container}}","start_time":"{{start}}","duration":"9.000000"} }
    """;

/// <summary>A minimal MP4 (1000 ticks a second) with two tracks; the second (ID 2, 15360 ticks a second) has the edit list.</summary>
static MemoryStream Mp4(byte[] editList, bool editsLast = false)
{
    var edits = Box("edts", editList);
    var media = Box("mdia", Box("mdhd", Header(15360)));
    var first = Box("trak", [.. Box("tkhd", Header(1)), .. media]);
    var second = Box("trak", [.. Box("tkhd", Header(2)), .. editsLast ? media : edits, .. editsLast ? edits : media]);
    return new MemoryStream([.. Box("ftyp", new byte[8]), .. Box("moov", [.. Box("mvhd", Header(1000)), .. first, .. second])]);
}

static byte[] EditListBox(byte version, params (long Length, long MediaTime)[] edits)
{
    var size = version == 1 ? 8 : 4;
    var entries = edits.SelectMany(edit => (byte[])[.. BigEndian(edit.Length, size), .. BigEndian(edit.MediaTime, size), 0, 1, 0, 0]);
    return Box("elst", [version, 0, 0, 0, .. BigEndian(edits.Length, 4), .. entries]);
}

/// <summary>Version 0 of mvhd, tkhd and mdhd: flags and two dates, then the field that matters here.</summary>
static byte[] Header(int value) => [.. new byte[12], .. BigEndian(value, 4), .. new byte[16]];
static byte[] Box(string type, byte[] content) => [.. BigEndian(content.Length + 8, 4), .. type.Select(letter => (byte)letter), .. content];
static byte[] BigEndian(long value, int size) => [.. Enumerable.Range(0, size).Select(index => (byte)(value >> (8 * (size - 1 - index))))];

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
