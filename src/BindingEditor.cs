namespace GTA6Wheel;

// Edit a private copy. The caller persists it only after the user confirms the dialog.
internal sealed class BindingEditor(WheelSettings original)
{
    private readonly Stack<WheelSettings> history = new();
    private WheelSettings current = original with { Mapping = (int[])original.Mapping.Clone() };
    private bool released;
    internal int Target { get; private set; } = -1;
    internal int Conflict { get; private set; } = -1;
    internal bool Listening => Target >= 0 && Conflict < 0;
    internal bool CanUndo => history.Count > 0;
    internal bool Changed => current.InvertForce != original.InvertForce ||
        !current.Mapping.AsSpan().SequenceEqual(original.Mapping);
    internal bool Inverted => current.InvertForce;
    internal int this[int action] => current.Mapping[action];
    internal int Find(int button) => button == 0 ? -1 : Array.IndexOf(current.Mapping, button);
    internal WheelSettings Snapshot() => current with { Mapping = (int[])current.Mapping.Clone() };

    internal void Begin(int action, ReadOnlySpan<bool> down)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)action, (uint)current.Mapping.Length);
        Target = action;
        Conflict = -1;
        released = !down.Contains(true);
    }

    internal void Cancel() => Target = Conflict = -1;

    // Ignore held buttons and chords until all buttons have been released.
    internal bool Capture(ReadOnlySpan<bool> down)
    {
        if (!Listening) return false;
        int index = down.IndexOf(true);
        if (index < 0) { released = true; return false; }
        if (!released) return false;
        released = false;
        if (index >= 128 || down[(index + 1)..].Contains(true)) return false;
        int button = index + 1;
        int previous = Find(button);
        if (previous >= 0 && previous != Target)
            Conflict = previous;
        else
            Assign(Target, button);
        return true;
    }

    internal void Resolve(bool swap)
    {
        if (Conflict < 0) throw new InvalidOperationException();
        var next = Snapshot();
        next.Mapping[Conflict] = swap ? this[Target] : 0;
        next.Mapping[Target] = this[Conflict];
        Commit(next);
    }

    private void Assign(int action, int button)
    {
        var next = Snapshot();
        next.Mapping[action] = button;
        Commit(next);
    }

    private void Commit(WheelSettings next)
    {
        Cancel();
        if (next.InvertForce == Inverted && next.Mapping.AsSpan().SequenceEqual(current.Mapping)) return;
        history.Push(current);
        current = next;
    }

    internal void Clear(int action) => Assign(action, 0);
    internal void Reset(bool t300) => Commit(current with { Mapping = WheelButtons.Defaults(t300) });
    internal void Invert(bool inverted) => Commit(current with { InvertForce = inverted });
    internal void Undo()
    {
        Cancel();
        if (history.TryPop(out var previous)) current = previous;
    }
}
