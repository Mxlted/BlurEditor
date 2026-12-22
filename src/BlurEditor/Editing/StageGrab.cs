using BlurEditor.Models;

namespace BlurEditor.Editing;

/// <summary>
/// Decides which masks a drag on the video may move or resize. While the playhead is inside its time range, that is any mask.
/// Outside its range it is only the mask the user picked there. Otherwise, drawing the next mask of a series over the
/// previous one would drag that one off the detail it covers.
/// Pure logic, no WPF: exercised by the logic tests.
/// </summary>
public sealed class StageGrab
{
    private BlurRegion? _picked;
    private bool _wasInRange;

    public bool CanGrab(BlurRegion region, TimeSpan time) => region.IsInRange(time) || ReferenceEquals(region, _picked);

    /// <summary>Call when a mask is selected, by whatever means.</summary>
    public void Pick(BlurRegion? region, TimeSpan time)
    {
        _picked = region;
        _wasInRange = region?.IsInRange(time) == true;
    }

    /// <summary>Call when the playhead or a time range has changed: leaving its range ends the pick.</summary>
    public void Update(TimeSpan time)
    {
        if (_picked is null) return;
        if (_picked.IsInRange(time)) _wasInRange = true;
        else if (_wasInRange) _picked = null;
    }
}
