using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using BlurEditor.Editing;
using BlurEditor.Models;

namespace BlurEditor.ViewModels;

public sealed class EditorSessionViewModel : INotifyPropertyChanged
{
    private readonly List<BlurRegion> _subscribedRegions = [];
    private BlurRegion? _selectedRegion;
    private VideoMetadata? _video;
    private TimeSpan _currentTime;
    private bool _bulkReplacing;

    public EditorSessionViewModel() => Regions.CollectionChanged += RegionsChanged;

    public ObservableCollection<BlurRegion> Regions { get; } = new();
    /// <summary>Whole-video trim/cut state. One instance for the session's lifetime; undo restores it in place.</summary>
    public ClipEdit Clip { get; } = new();
    public VideoMetadata? Video { get => _video; private set => SetField(ref _video, value); }
    public BlurRegion? SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            if (SetField(ref _selectedRegion, value)) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasSelection)));
        }
    }
    public TimeSpan CurrentTime { get => _currentTime; set => SetField(ref _currentTime, value); }
    public bool HasVideo => Video is not null;
    public bool HasSelection => SelectedRegion is not null;
    public bool HasEnabledRegions => Regions.Any(r => r.Enabled);

    public void Load(VideoMetadata video)
    {
        Regions.Clear();
        SelectedRegion = null;
        CurrentTime = TimeSpan.Zero;
        Video = video;
        Clip.Reset(video.Duration);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasVideo)));
    }

    public void Clear()
    {
        Regions.Clear();
        SelectedRegion = null;
        Video = null;
        CurrentTime = TimeSpan.Zero;
        Clip.Reset(TimeSpan.Zero);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasVideo)));
    }

    public BlurRegion AddRegion(NormalizedRect bounds, BlurStrength strength)
    {
        var region = new BlurRegion
        {
            Name = NextFreeName(),
            Bounds = bounds,
            Strength = strength,
            TimingMode = MaskTimingMode.EntireVideo,
            Start = TimeSpan.Zero,
            End = Video?.Duration ?? TimeSpan.Zero
        };
        Regions.Add(region);
        SelectedRegion = region;
        return region;
    }

    public void RemoveSelected()
    {
        if (SelectedRegion is null) return;
        var index = Regions.IndexOf(SelectedRegion);
        Regions.Remove(SelectedRegion);
        SelectedRegion = Regions.Count == 0 ? null : Regions[Math.Clamp(index - 1, 0, Regions.Count - 1)];
    }

    /// <summary>"Blur N" with the smallest N not already used by an existing mask name.</summary>
    public string NextFreeName()
    {
        var used = new HashSet<string>(Regions.Select(region => region.Name), StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
        {
            var candidate = $"Blur {n}";
            if (!used.Contains(candidate)) return candidate;
        }
    }

    public EditorSnapshot Capture() => EditorSnapshot.Capture(Regions, SelectedRegion?.Id, Clip);

    /// <summary>Restores a snapshot: regions are replaced by fresh clones (one resubscription pass), the <see cref="Clip"/> instance is updated in place.</summary>
    public void Apply(EditorSnapshot snapshot)
    {
        _bulkReplacing = true;
        try
        {
            Regions.Clear();
            foreach (var region in snapshot.Regions) Regions.Add(region.Clone());
        }
        finally
        {
            _bulkReplacing = false;
        }
        RegionsChanged(Regions, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        SelectedRegion = snapshot.SelectedId is null ? null : Regions.FirstOrDefault(region => region.Id == snapshot.SelectedId);
        Clip.CopyFrom(snapshot.Clip);
    }

    private void RegionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_bulkReplacing) return;
        // Reset (Clear, raised by Load/Clear/Apply) carries no OldItems, so resync against the live
        // collection instead of trusting the delta — otherwise removed regions keep their handler attached.
        foreach (var region in _subscribedRegions) region.PropertyChanged -= RegionChanged;
        _subscribedRegions.Clear();
        foreach (var region in Regions)
        {
            region.PropertyChanged += RegionChanged;
            _subscribedRegions.Add(region);
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Regions)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasEnabledRegions)));
    }

    private void RegionChanged(object? sender, PropertyChangedEventArgs e)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Regions)));
        if (e.PropertyName == nameof(BlurRegion.Enabled))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasEnabledRegions)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}
