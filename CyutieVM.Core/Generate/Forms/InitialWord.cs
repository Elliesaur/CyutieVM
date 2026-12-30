using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>A location where a form keeps a value and the value it starts with.</summary>
internal sealed class InitialWord
{
    public InitialWord(LifetimeClass where, long at, long opens)
    {
        if (at < 0)
            throw new ArgumentOutOfRangeException(
                nameof(at), at, "A location a form keeps a word in is a position of its own class.");

        Where = where;
        At = at;
        Value = opens;
    }

    public LifetimeClass Where { get; }

    public long At { get; }

    public long Value { get; }
}
