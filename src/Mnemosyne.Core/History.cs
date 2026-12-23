namespace Mnemosyne.Core;

/// <summary>One step that can be undone and done again. Bytes says how much memory it holds.</summary>
public sealed record HistoryEntry(string Label, Action Undo, Action Redo, long Bytes = 0);

/// <summary>
/// Undo and redo. Several changes can be grouped so one Ctrl+Z undoes them all (an AI request, for example).
/// The oldest steps are dropped when there are too many, or when the pictures they remember use too much memory.
/// </summary>
public sealed class History
{
    int limit = 100;
    long budget = 1024L * 1024 * 1024;
    readonly List<HistoryEntry> undoStack = [];
    readonly List<HistoryEntry> redoStack = [];
    string? groupLabel;
    List<HistoryEntry>? group;

    public event Action? Changed;

    public bool InGroup => group is not null;
    public long MemoryUsed => undoStack.Sum(e => e.Bytes) + redoStack.Sum(e => e.Bytes);
    /// <summary>How many steps were ever added. Goes up with every change that can be undone.</summary>
    public long Added { get; private set; }

    public string? UndoLabel => undoStack.Count > 0 ? undoStack[^1].Label : null;
    public string? RedoLabel => redoStack.Count > 0 ? redoStack[^1].Label : null;
    public IReadOnlyList<string> Done => undoStack.Select(e => e.Label).ToList();
    /// <summary>Steps that can be done again, the next one first.</summary>
    public IReadOnlyList<string> Undone => Enumerable.Reverse(redoStack).Select(e => e.Label).ToList();

    public void Configure(int steps, long bytes)
    {
        limit = Math.Max(1, steps);
        budget = Math.Max(1, bytes);
        Trim();
        Changed?.Invoke();
    }

    void Trim()
    {
        long used = MemoryUsed;
        while (redoStack.Count > 0 && used > budget)
        {
            used -= redoStack[0].Bytes;
            redoStack.RemoveAt(0);
        }
        while (undoStack.Count > 1 && (undoStack.Count > limit || used > budget))
        {
            used -= undoStack[0].Bytes;
            undoStack.RemoveAt(0);
        }
    }

    public void Record(HistoryEntry entry)
    {
        if (group is not null)
        {
            group.Add(entry);
            return;
        }
        undoStack.Add(entry);
        Added++;
        redoStack.Clear();
        Trim();
        Changed?.Invoke();
    }

    public bool BeginGroup(string label)
    {
        if (group is not null) return false;
        groupLabel = label;
        group = [];
        return true;
    }

    public void EndGroup()
    {
        if (group is null) return;
        var entries = group;
        string label = groupLabel ?? "";
        group = null;
        if (entries.Count == 0) return;
        if (entries.Count == 1)
        {
            Record(entries[0] with { Label = label });
            return;
        }
        Record(new HistoryEntry(label,
            () => { for (int i = entries.Count - 1; i >= 0; i--) entries[i].Undo(); },
            () => { foreach (var e in entries) e.Redo(); },
            entries.Sum(e => e.Bytes)));
    }

    /// <summary>Everything recorded while fn runs becomes one undo step (or joins the group already open).</summary>
    public T Grouped<T>(string label, Func<T> fn)
    {
        bool mine = BeginGroup(label);
        try
        {
            var result = fn();
            if (mine) EndGroup();
            return result;
        }
        catch when (mine)
        {
            // It broke halfway: take back what was already done, so the picture is as it was.
            var done = group!;
            group = null;
            for (int i = done.Count - 1; i >= 0; i--) done[i].Undo();
            throw;
        }
    }

    public string? Undo()
    {
        if (group is not null || undoStack.Count == 0) return null;
        var e = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        e.Undo();
        redoStack.Add(e);
        Changed?.Invoke();
        return e.Label;
    }

    public string? Redo()
    {
        if (group is not null || redoStack.Count == 0) return null;
        var e = redoStack[^1];
        redoStack.RemoveAt(redoStack.Count - 1);
        e.Redo();
        undoStack.Add(e);
        Changed?.Invoke();
        return e.Label;
    }

    /// <summary>Undoes or redoes until exactly count steps are done.</summary>
    public void GoTo(int count)
    {
        while (undoStack.Count > count && Undo() is not null) { }
        while (undoStack.Count < count && Redo() is not null) { }
    }

    public void Clear()
    {
        undoStack.Clear();
        redoStack.Clear();
        group = null;
        Changed?.Invoke();
    }
}
