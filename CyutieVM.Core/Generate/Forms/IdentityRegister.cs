using CyutieVM.Core.Compile.Scheduling;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Numbers the types one build uses.</summary>
internal sealed class IdentityRegister
{
    public IdentityRegister(int held)
        : this(new FirstRequestedNumbering<int, int>(
            0,
            held >= 1
                ? held
                : throw new ArgumentOutOfRangeException(nameof(held), held, "A form distinguishes at least one type.")))
    {
    }

    private IdentityRegister(FirstRequestedNumbering<int, int> types, ITypeTags? tags = null)
    {
        Types = types;
        Tags = tags;
    }

    public int Numbered => Types.Count;

    /// <summary>Gets the values the types store or null if the form decides each type alone.</summary>
    public ITypeTags? Tags { get; private set; }

    /// <summary>Gets the numbering of the types. A pass compiled on several threads reads it.</summary>
    internal FirstRequestedNumbering<int, int> Types { get; }

    public int NumberOf(int type)
    {
        return Types.NumberOf(type, type)
               ?? throw new FormCompositionException(
                   $"This build names more than the {Types.Capacity} types the chosen Identity form distinguishes. Two "
                   + "of them would share one key and a type test on either would match both.");
    }

    // The values must be known before the first method is lowered.
    public void Relate(ITypeTags tags)
    {
        Tags = tags;
    }

    /// <summary>Creates a register with the same values over another numbering.</summary>
    internal IdentityRegister Over(FirstRequestedNumbering<int, int> types)
    {
        return new IdentityRegister(types, Tags);
    }
}
