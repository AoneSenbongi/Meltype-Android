// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.AndroidCore;

public sealed record GodanStroke(string Key, GodanDirection Direction, GodanAction Action, bool Shift);
public sealed record GodanInputSnapshot(string Raw, string Reading, string Pending, bool Converting);
public sealed record GodanEdit(long Sequence, string Operation, GodanStroke? Stroke,
    GodanInputSnapshot Before, GodanInputSnapshot After);

// Current composition only: no files, committed text archive or learning.
public sealed class GodanCompositionState
{
    private readonly List<GodanEdit> _edits = [];
    private readonly IReadOnlyList<GodanEdit> _view;
    public GodanCompositionState() => _view = _edits.AsReadOnly();
    public IReadOnlyList<GodanEdit> Edits => _view;
    public GodanInputSnapshot Current { get; private set; } = new("", "", "", false);
    internal void Record(string operation, GodanStroke? stroke, GodanInputSnapshot before, GodanInputSnapshot after)
    {
        Current = after;
        if (before.Raw.Length == 0 && after.Raw.Length == 0 && _edits.Count == 0) return;
        _edits.Add(new(_edits.Count + 1L, operation, stroke, before, after));
    }
    internal void Clear()
    {
        _edits.Clear();
        Current = new("", "", "", false);
    }
}
