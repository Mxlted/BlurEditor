namespace BlurEditor.Editing;

/// <summary>
/// When the frame on screen at an edit point started. The two differ only when the next frame starts a moment after the edit
/// point: strictly the earlier one is still on screen, but the preview already shows the later one.
/// </summary>
public readonly record struct FrameOnScreen(TimeSpan Earliest, TimeSpan Latest);

/// <summary>One kept range as the export cuts it: the source time it spans and the frames it shows.</summary>
/// <param name="FirstFrame">Frames that started before this are not part of the piece.</param>
/// <param name="EndFrame">Frames that started at or after this are not part of the piece; <c>null</c> keeps the rest of the video.</param>
public readonly record struct KeptPiece(TimeSpan Start, TimeSpan End, TimeSpan FirstFrame, TimeSpan? EndFrame);

/// <summary>
/// Ties edit points to whole frames. A frame stays on screen until the next one starts, so an edit point usually falls
/// <em>inside</em> a frame, while FFmpeg's filters only know when each frame started. Comparing that with the raw edit
/// point would leave the frame the user was looking at uncovered, or on the wrong side of a cut.
/// Pure logic, no WPF or FFmpeg: exercised by the logic tests.
/// </summary>
/// <param name="frameDuration">Usual time between frames, for edit points missing from <paramref name="measured"/>.</param>
/// <param name="measured">Edit point → the frame on screen at that moment, as found in the source.</param>
public sealed class FrameTiming(TimeSpan frameDuration, IReadOnlyDictionary<TimeSpan, FrameOnScreen>? measured = null)
{
    /// <summary>Containers round frame times, some to whole milliseconds: a frame starting this soon after an edit point has started.</summary>
    public static readonly TimeSpan Rounding = TimeSpan.FromMilliseconds(0.6);
    /// <summary>
    /// The preview seeks this far past the requested time. Windows' player cuts positions down to whole milliseconds, which
    /// would otherwise show the frame before the one that starts exactly there.
    /// </summary>
    public static readonly TimeSpan PreviewLead = TimeSpan.FromMilliseconds(2);
    /// <summary>A cut moves back at most this far to reach the start of a frame, taking the audio with it.</summary>
    private static readonly TimeSpan MaximumSnap = TimeSpan.FromMilliseconds(50);
    /// <summary>For at most this long the frame before a cut is held, rather than showing the frame the user cut away.</summary>
    private static readonly TimeSpan MaximumHold = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(1);
    /// <summary>Never assume frames are closer together than this: the few files that cannot be measured also tend to misstate their rate.</summary>
    private static readonly TimeSpan MinimumGuess = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Frame starts from here on are covered by a mask starting at <paramref name="time"/>, including the frame already on
    /// screen. Where there is any doubt this covers one frame more, never one less.
    /// </summary>
    public TimeSpan MaskStart(TimeSpan time) =>
        TimeSpanExtensions.Max(TimeSpan.Zero, OnScreen(time) is { } frame ? frame.Earliest - Margin : BeforeUnknownFrame(time));

    /// <summary>
    /// The kept ranges with their cuts moved back to where the frame on screen started, so that frame belongs to the piece
    /// <em>after</em> the cut. A frame that has been up for a while (a still part of a screen recording) is shown on both sides
    /// instead. When it is unclear which frame was on screen neither side gets it: removed content must never reappear at a join.
    /// </summary>
    public IReadOnlyList<KeptPiece> Align(IReadOnlyList<TimeRange> ranges, TimeSpan duration)
    {
        var pieces = new List<KeptPiece>(ranges.Count);
        foreach (var range in ranges)
        {
            var (start, firstFrame) = range.Start <= PreviewLead ? default : AlignStart(range.Start);
            if (range.End >= duration - PreviewLead)
            {
                pieces.Add(new KeptPiece(start, range.End, firstFrame, null));
                continue;
            }
            var (end, endFrame) = AlignEnd(range.End);
            if (end <= start) end = range.End;
            // Both cuts fall inside one frame: show it, rather than nothing at all.
            if (endFrame <= firstFrame) endFrame = range.End - Margin;
            pieces.Add(new KeptPiece(start, end, firstFrame, endFrame));
        }
        return pieces;
    }

    private (TimeSpan Time, TimeSpan Frame) AlignStart(TimeSpan time)
    {
        var frame = OnScreen(time)?.Latest ?? time;
        return (Snap(time, frame), TimeSpanExtensions.Max(TimeSpan.Zero, frame - Margin));
    }

    private (TimeSpan Time, TimeSpan Frame) AlignEnd(TimeSpan time)
    {
        if (OnScreen(time)?.Earliest is not { } frame) return (time, BeforeUnknownFrame(time));
        return (Snap(time, frame), (time - frame <= MaximumHold ? frame : time) - Margin);
    }

    private FrameOnScreen? OnScreen(TimeSpan time) =>
        measured is not null && measured.TryGetValue(time, out var frame) ? frame : null;

    private static TimeSpan Snap(TimeSpan time, TimeSpan frame) => time - frame <= MaximumSnap ? frame : time;

    /// <summary>Early enough that the frame on screen at <paramref name="time"/>, whichever it is, started after this.</summary>
    private TimeSpan BeforeUnknownFrame(TimeSpan time) => time - TimeSpanExtensions.Max(frameDuration, MinimumGuess) + Rounding;
}
