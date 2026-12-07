using System.Globalization;
using BlurEditor.Models;

namespace BlurEditor.Editing;

public sealed record EditorSnapshot(IReadOnlyList<BlurRegion> Regions, Guid? SelectedId, ClipEdit Clip)
{
    // Control characters cannot come from a user-typed name, so fields and regions can never be confused.
    private const char FieldSeparator = '\u001F';
    private const char RegionSeparator = '\u001E';

    public static EditorSnapshot Capture(IEnumerable<BlurRegion> regions, Guid? selectedId, ClipEdit clip) =>
        new(regions.Select(region => region.Clone()).ToArray(), selectedId, clip.Clone());

    public string Fingerprint => string.Join(RegionSeparator, Regions.Select(region =>
        string.Join(FieldSeparator, region.Id, region.Name, region.Style, Invariant(region.Bounds), region.Strength,
            region.CustomStrength, region.TimingMode, region.Start.Ticks, region.End.Ticks, region.Enabled, region.SolidColor, region.DrawStartColor)))
        + "#" + Clip.Fingerprint;

    private static string Invariant(NormalizedRect rect) =>
        string.Join(',', new[] { rect.X, rect.Y, rect.Width, rect.Height }.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));
}

public sealed class UndoRedoService
{
    private readonly Stack<(EditorSnapshot Before, EditorSnapshot After)> _undo = new();
    private readonly Stack<(EditorSnapshot Before, EditorSnapshot After)> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public event EventHandler? Changed;

    public void Record(EditorSnapshot before, EditorSnapshot after)
    {
        if (before.Fingerprint == after.Fingerprint) return;
        _undo.Push((before, after));
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public EditorSnapshot? Undo()
    {
        if (!_undo.TryPop(out var item)) return null;
        _redo.Push(item);
        Changed?.Invoke(this, EventArgs.Empty);
        return item.Before;
    }

    public EditorSnapshot? Redo()
    {
        if (!_redo.TryPop(out var item)) return null;
        _undo.Push(item);
        Changed?.Invoke(this, EventArgs.Empty);
        return item.After;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
