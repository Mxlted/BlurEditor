using BlurEditor.Editing;
using BlurEditor.Models;
using BlurEditor.Services;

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
    ("single filter contains crop blur and position", SingleFilter),
    ("timed multi-filter uses enable expression", TimedMultipleFilters),
    ("entire-video filter has no timing expression", EntireVideoFilter),
    ("export arguments preserve complex paths structurally", StructuredExportArguments),
    ("filename suggestion uses blurred suffix", FilenameSuggestion),
    ("filename collisions increment safely", FilenameCollision),
    ("timing clamps to source duration", TimingClamps),
    ("zero-start entire-video range is valid", ZeroStartTiming),
    ("pixelate filter uses area downscale and neighbor upscale", PixelateFilter),
    ("solid filter uses drawbox fill", SolidFilter),
    ("pixelate tiny region clamps to at least 2px", PixelateTinyRegionClamps),
    ("clone with new id gets new id and copy name", CloneWithNewIdCopies),
    ("fingerprint changes when style or name changes", FingerprintTracksStyleAndName),
    ("clone preserves id", ClonePreservesId),
    ("bare timecode numbers are seconds not days", BareTimecodeIsSeconds),
    ("full timecodes still parse", FullTimecodeParses)
};

var failures = new List<string>();
foreach (var (name, run) in tests)
{
    try { run(); Console.WriteLine($"PASS  {name}"); }
    catch (Exception exception) { failures.Add($"FAIL  {name}: {exception.Message}"); Console.WriteLine(failures[^1]); }
}
Console.WriteLine($"{tests.Length - failures.Count}/{tests.Length} tests passed.");
if (failures.Count > 0) Environment.Exit(1);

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
    Contains("crop=576:432:192:216,scale=36:27:flags=area,scale=576:432:flags=neighbor[blur0]", graph);
    False(graph.Contains("gblur", StringComparison.Ordinal));
}

static void SolidFilter()
{
    var region = Region(new NormalizedRect(.1, .2, .3, .4));
    region.Style = CensorStyle.Solid;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("crop=576:432:192:216,drawbox=x=0:y=0:w=iw:h=ih:color=black:t=fill[blur0]", graph);
    False(graph.Contains("gblur", StringComparison.Ordinal));
}

static void PixelateTinyRegionClamps()
{
    var region = Region(new NormalizedRect(0, 0, 10d / 1920d, 10d / 1080d));
    region.Style = CensorStyle.Pixelate;
    region.Strength = BlurStrength.High;
    var graph = new FfmpegFilterGraphBuilder().Build(Metadata(), new[] { region });
    Contains("scale=2:2:flags=area,scale=10:10:flags=neighbor", graph);
}

static void CloneWithNewIdCopies()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    region.Style = CensorStyle.Solid;
    region.TimingMode = MaskTimingMode.CustomRange;
    region.Start = TimeSpan.FromSeconds(1);
    region.End = TimeSpan.FromSeconds(5);
    var copy = region.CloneWithNewId();
    True(copy.Id != region.Id);
    Equal("Blur 1 copy", copy.Name);
    Equal(region.Bounds, copy.Bounds);
    Equal(region.Style, copy.Style);
    Equal(region.Strength, copy.Strength);
    Equal(region.TimingMode, copy.TimingMode);
    Equal(region.Start, copy.Start);
    Equal(region.End, copy.End);
    Equal(region.Enabled, copy.Enabled);
}

static void FingerprintTracksStyleAndName()
{
    var region = Region(new NormalizedRect(.1, .1, .2, .2));
    var original = EditorSnapshot.Capture(new[] { region }, region.Id).Fingerprint;
    region.Style = CensorStyle.Pixelate;
    var afterStyle = EditorSnapshot.Capture(new[] { region }, region.Id).Fingerprint;
    True(original != afterStyle);
    region.Name = "Face";
    var afterName = EditorSnapshot.Capture(new[] { region }, region.Id).Fingerprint;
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
