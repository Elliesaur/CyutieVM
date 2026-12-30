namespace CyutieVM.Core.Compile.Injection.Opening;

/// <summary>One assignment at the start of a body.</summary>
internal sealed class OpeningStatement
{
    internal OpeningStatement(
        int start, int end, int? local, string? field, IReadOnlySet<int> localsRead, bool readsState)
    {
        Start = start;
        End = end;
        Local = local;
        Field = field;
        LocalsRead = localsRead;
        ReadsState = readsState;
    }

    internal int Start { get; }

    /// <summary>Gets the index one past the statement's last instruction.</summary>
    internal int End { get; }

    /// <summary>Gets the local the statement writes or <c>null</c> when it writes a field.</summary>
    internal int? Local { get; }

    /// <summary>Gets the field the statement writes or <c>null</c> when it writes a local.</summary>
    internal string? Field { get; }

    internal IReadOnlySet<int> LocalsRead { get; }

    /// <summary>Gets whether the statement or a call in it reads a field or a static.</summary>
    internal bool ReadsState { get; }

    internal bool IsIndependentOf(OpeningStatement other)
    {
        if (Local is { } mine && other.Local == mine) return false;
        if (Field is { } named && other.Field == named) return false;

        if (other.Local is { } theirs && LocalsRead.Contains(theirs)) return false;
        if (Local is { } ours && other.LocalsRead.Contains(ours)) return false;

        if (Field is not null && other.ReadsState) return false;
        if (other.Field is not null && ReadsState) return false;

        return true;
    }
}
