using System.Globalization;

namespace BlurEditor.Editing;

/// <summary>A half-open span of source time, <c>[Start, End)</c>.</summary>
public readonly record struct TimeRange(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Length => End > Start ? End - Start : TimeSpan.Zero;
    public override string ToString() => $"{Start.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)}-{End.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)}";

    /// <summary>True when <paramref name="ranges"/> is absent or a single range spanning the whole <paramref name="duration"/>, i.e. no trim/cut chain is needed.</summary>
    public static bool CoversWhole(IReadOnlyList<TimeRange>? ranges, TimeSpan duration) =>
        ranges is null ||
        ranges.Count == 1 && ranges[0].Start <= TimeSpan.Zero && ranges[0].End >= duration;
}

/// <summary>One piece of the clip strip between two boundaries (trim edge, cut point or removed-range edge).</summary>
public sealed record ClipSegment(TimeRange Range, bool IsRemoved);

/// <summary>
/// Trim + cut model for the whole video, independent of masks. Times are always <em>source</em> times.
/// The output is the trimmed range <c>[TrimStart, TrimEnd]</c> minus every removed range; cut points only
/// subdivide that range into selectable segments and never change the output on their own.
/// Pure logic, no WPF: exercised by the logic tests.
/// </summary>
public sealed class ClipEdit
{
    public static readonly TimeSpan MinimumSegment = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan Epsilon = TimeSpan.FromMilliseconds(1);

    private readonly List<TimeSpan> _cuts = [];
    private readonly List<TimeRange> _removed = [];

    public TimeSpan Duration { get; private set; }
    public TimeSpan TrimStart { get; private set; }
    public TimeSpan TrimEnd { get; private set; }
    public IReadOnlyList<TimeSpan> Cuts => _cuts;
    /// <summary>Cuts that currently fall strictly inside the trim range (beyond <see cref="Epsilon"/> of either edge), i.e. the ones that subdivide the strip.</summary>
    public IEnumerable<TimeSpan> VisibleCuts => _cuts.Where(cut => cut > TrimStart + Epsilon && cut < TrimEnd - Epsilon);
    public IReadOnlyList<TimeRange> Removed => _removed;

    /// <summary>Raised after any mutation that changed state.</summary>
    public event EventHandler? Changed;

    /// <summary>True when the export would differ from the untouched source (trimmed or something removed).</summary>
    public bool HasEdits => Duration > TimeSpan.Zero && (TrimStart > TimeSpan.Zero || TrimEnd < Duration || _removed.Count > 0);
    public bool HasCuts => _cuts.Count > 0;

    public void Reset(TimeSpan duration)
    {
        Duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        TrimStart = TimeSpan.Zero;
        TrimEnd = Duration;
        _cuts.Clear();
        _removed.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- trim

    public bool SetTrimStart(TimeSpan value)
    {
        var max = TrimEnd - MinimumSegment;
        if (max < TimeSpan.Zero) max = TimeSpan.Zero;
        value = value.Clamp(TimeSpan.Zero, max);
        // Never leave a sliver shorter than MinimumSegment between the trim edge and the first cut it exposes:
        // snap onto the cut (which then stops being visible) or back to a full minimum segment before it.
        var cut = _cuts.FirstOrDefault(cut => cut > value && cut < TrimEnd, TimeSpan.MinValue);
        if (cut != TimeSpan.MinValue && cut - value < MinimumSegment - Epsilon)
            value = ((cut - value) * 2 < MinimumSegment ? cut : cut - MinimumSegment).Clamp(TimeSpan.Zero, max);
        if (value == TrimStart) return false;
        TrimStart = value;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool SetTrimEnd(TimeSpan value)
    {
        var min = TrimStart + MinimumSegment;
        if (min > Duration) min = Duration;
        value = value.Clamp(min, Duration);
        var cut = _cuts.LastOrDefault(cut => cut < value && cut > TrimStart, TimeSpan.MinValue);
        if (cut != TimeSpan.MinValue && value - cut < MinimumSegment - Epsilon)
            value = ((value - cut) * 2 < MinimumSegment ? cut : cut + MinimumSegment).Clamp(min, Duration);
        if (value == TrimEnd) return false;
        TrimEnd = value;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ---------------------------------------------------------------- cuts

    /// <summary>True when a cut at <paramref name="time"/> would create a new boundary (inside the trim range, not on top of another).</summary>
    public bool CanCutAt(TimeSpan time) =>
        Duration > TimeSpan.Zero &&
        time > TrimStart + MinimumSegment - Epsilon && time < TrimEnd - MinimumSegment + Epsilon &&
        _cuts.All(cut => (cut - time).Duration() >= MinimumSegment);

    public bool AddCut(TimeSpan time)
    {
        if (!CanCutAt(time)) return false;
        _cuts.Add(time);
        _cuts.Sort();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ---------------------------------------------------------------- segments

    /// <summary>
    /// Segments between consecutive boundaries inside the trim range, in time order. Removed-range edges are
    /// boundaries too, so a removed range always shows up as its own segment (and stays restorable) even when the
    /// trim edge that once delimited it has moved away. Merging the kept segments always equals <see cref="KeptRanges"/>.
    /// </summary>
    public IReadOnlyList<ClipSegment> Segments()
    {
        var result = new List<ClipSegment>();
        if (Duration <= TimeSpan.Zero || TrimEnd <= TrimStart) return result;
        var previous = TrimStart;
        foreach (var boundary in Boundaries())
        {
            result.Add(new ClipSegment(new TimeRange(previous, boundary), IsCovered(previous, boundary)));
            previous = boundary;
        }
        result.Add(new ClipSegment(new TimeRange(previous, TrimEnd), IsCovered(previous, TrimEnd)));
        return result;
    }

    /// <summary>Visible cuts plus removed-range edges strictly inside the trim range, sorted, with boundaries within <see cref="Epsilon"/> collapsed.</summary>
    private IEnumerable<TimeSpan> Boundaries()
    {
        var lower = TrimStart + Epsilon;
        var upper = TrimEnd - Epsilon;
        TimeSpan? last = null;
        foreach (var boundary in _cuts.Concat(_removed.SelectMany(range => new[] { range.Start, range.End }))
                     .Where(time => time > lower && time < upper)
                     .Order())
        {
            if (last is { } previous && boundary - previous < Epsilon) continue;
            last = boundary;
            yield return boundary;
        }
    }

    public ClipSegment? SegmentAt(TimeSpan time) =>
        Segments().FirstOrDefault(segment => time >= segment.Range.Start && (time < segment.Range.End || segment.Range.End == TrimEnd && time <= TrimEnd));

    /// <summary>Finds the current segment whose range matches <paramref name="range"/> (used to revalidate a selection after undo).</summary>
    public ClipSegment? FindSegment(TimeRange range) =>
        Segments().FirstOrDefault(segment => Near(segment.Range.Start, range.Start) && Near(segment.Range.End, range.End));

    public bool RemoveSegment(TimeRange range)
    {
        if (range.Length < Epsilon) return false;
        _removed.Add(range);
        Normalize();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool RestoreSegment(TimeRange range)
    {
        if (range.Length < Epsilon || !IsCovered(range.Start, range.End)) return false;
        var next = new List<TimeRange>();
        foreach (var removed in _removed)
        {
            if (removed.End <= range.Start || removed.Start >= range.End) { next.Add(removed); continue; }
            if (removed.Start < range.Start) next.Add(new TimeRange(removed.Start, range.Start));
            if (removed.End > range.End) next.Add(new TimeRange(range.End, removed.End));
        }
        _removed.Clear();
        _removed.AddRange(next);
        Normalize();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    // ---------------------------------------------------------------- output

    /// <summary>Source ranges that survive into the export, merged and in time order.</summary>
    public IReadOnlyList<TimeRange> KeptRanges()
    {
        var result = new List<TimeRange>();
        if (Duration <= TimeSpan.Zero || TrimEnd <= TrimStart) return result;
        var cursor = TrimStart;
        foreach (var removed in _removed.OrderBy(range => range.Start))
        {
            if (removed.End <= cursor) continue;
            if (removed.Start >= TrimEnd) break;
            if (removed.Start > cursor + Epsilon) result.Add(new TimeRange(cursor, Min(removed.Start, TrimEnd)));
            cursor = Max(cursor, removed.End);
        }
        if (cursor < TrimEnd - Epsilon) result.Add(new TimeRange(cursor, TrimEnd));
        return result;
    }

    public TimeSpan OutputDuration => TimeSpan.FromTicks(KeptRanges().Sum(range => range.Length.Ticks));

    /// <summary>True when <paramref name="time"/> falls inside a kept range.</summary>
    public bool IsKept(TimeSpan time) => KeptRanges().Any(range => time >= range.Start && time < range.End);

    /// <summary>
    /// The time playback should be at: <paramref name="time"/> itself when kept, otherwise the start of the next kept
    /// range, or <c>null</c> when nothing kept remains after it (playback should stop).
    /// </summary>
    public TimeSpan? NextKeptTime(TimeSpan time)
    {
        foreach (var range in KeptRanges())
        {
            if (time >= range.Start && time < range.End) return time;
            if (time < range.Start) return range.Start;
        }
        return null;
    }

    /// <summary>Last kept instant, i.e. where playback of the edited clip ends.</summary>
    public TimeSpan LastKeptTime => KeptRanges() is { Count: > 0 } kept ? kept[^1].End : TrimEnd;

    // ---------------------------------------------------------------- snapshots

    public string Fingerprint =>
        $"{TrimStart.Ticks}:{TrimEnd.Ticks}|{string.Join(',', _cuts.Select(cut => cut.Ticks))}|{string.Join(',', _removed.Select(range => $"{range.Start.Ticks}-{range.End.Ticks}"))}";

    public ClipEdit Clone()
    {
        var clone = new ClipEdit();
        clone.CopyFromCore(this);
        return clone;
    }

    /// <summary>Replaces this instance's state in place (keeps subscribers) and raises <see cref="Changed"/> when anything differed.</summary>
    public void CopyFrom(ClipEdit other)
    {
        var before = $"{Fingerprint}#{Duration.Ticks}";
        CopyFromCore(other);
        if (before != $"{Fingerprint}#{Duration.Ticks}") Changed?.Invoke(this, EventArgs.Empty);
    }

    private void CopyFromCore(ClipEdit other)
    {
        Duration = other.Duration;
        TrimStart = other.TrimStart;
        TrimEnd = other.TrimEnd;
        _cuts.Clear();
        _cuts.AddRange(other._cuts);
        _removed.Clear();
        _removed.AddRange(other._removed);
    }

    // ---------------------------------------------------------------- helpers

    private bool IsCovered(TimeSpan start, TimeSpan end)
    {
        // Every instant of [start, end] must lie inside the (already merged) removed list.
        if (end - start < Epsilon) return false;
        var cursor = start;
        foreach (var removed in _removed.OrderBy(range => range.Start))
        {
            if (removed.End < cursor - Epsilon) continue;
            if (removed.Start > cursor + Epsilon) return false;
            cursor = Max(cursor, removed.End);
            if (cursor >= end - Epsilon) return true;
        }
        return cursor >= end - Epsilon;
    }

    /// <summary>Sorts and merges touching/overlapping removed ranges and drops empty ones.</summary>
    private void Normalize()
    {
        var merged = new List<TimeRange>();
        foreach (var range in _removed.Where(range => range.Length >= Epsilon).OrderBy(range => range.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End + Epsilon)
                merged[^1] = new TimeRange(merged[^1].Start, Max(merged[^1].End, range.End));
            else
                merged.Add(range);
        }
        _removed.Clear();
        _removed.AddRange(merged);
    }

    private static bool Near(TimeSpan a, TimeSpan b) => (a - b).Duration() < Epsilon;
    private static TimeSpan Min(TimeSpan a, TimeSpan b) => TimeSpanExtensions.Min(a, b);
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => TimeSpanExtensions.Max(a, b);
}
