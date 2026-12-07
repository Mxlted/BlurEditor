using BlurEditor.Models;

namespace BlurEditor.Editing;

/// <summary>Tracks exact mask identities, without hash signatures that collide in larger sessions.</summary>
public sealed class MaskPreviewActivity
{
    private readonly HashSet<Guid> _active = [];

    public static bool IsActive(BlurRegion region, TimeSpan time) => region.Enabled &&
        (region.TimingMode == MaskTimingMode.EntireVideo || (time >= region.Start && time <= region.End));

    /// <returns>True only when the visible set changed. The usual playback tick allocates nothing.</returns>
    public bool Update(IList<BlurRegion> regions, TimeSpan time)
    {
        var count = 0;
        var changed = false;
        for (var index = 0; index < regions.Count; index++)
        {
            var region = regions[index];
            if (!IsActive(region, time)) continue;
            count++;
            if (!_active.Contains(region.Id)) changed = true;
        }
        if (!changed && count == _active.Count) return false;
        _active.Clear();
        for (var index = 0; index < regions.Count; index++)
            if (IsActive(regions[index], time)) _active.Add(regions[index].Id);
        return true;
    }

    public void Clear() => _active.Clear();
}
