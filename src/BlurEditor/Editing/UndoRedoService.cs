using BlurEditor.Models;

namespace BlurEditor.Editing;

public sealed record EditorSnapshot(IReadOnlyList<BlurRegion> Regions, Guid? SelectedId)
{
    public static EditorSnapshot Capture(IEnumerable<BlurRegion> regions, Guid? selectedId) =>
        new(regions.Select(region => region.Clone()).ToArray(), selectedId);

    public string Fingerprint => string.Join("|", Regions.Select(region =>
        $"{region.Id}:{region.Name}:{region.Style}:{region.Bounds}:{region.Strength}:{region.TimingMode}:{region.Start.Ticks}:{region.End.Ticks}:{region.Enabled}"));
}

public sealed class UndoRedoService
{
    private readonly Stack<(EditorSnapshot Before, EditorSnapshot After)> _undo = new();
    private readonly Stack<(EditorSnapshot Before, EditorSnapshot After)> _redo = new();

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Record(EditorSnapshot before, EditorSnapshot after)
    {
        if (before.Fingerprint == after.Fingerprint) return;
        _undo.Push((before, after));
        _redo.Clear();
    }

    public EditorSnapshot? Undo()
    {
        if (!_undo.TryPop(out var item)) return null;
        _redo.Push(item);
        return item.Before;
    }

    public EditorSnapshot? Redo()
    {
        if (!_redo.TryPop(out var item)) return null;
        _undo.Push(item);
        return item.After;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }
}
