namespace CyutieVM.Core.Compile.Describing;

/// <summary>Represents a tree of operations over 64 bit values.</summary>
internal sealed class Derivation
{
    private Derivation(
        string? name, long literal, bool isLiteral, DerivationOperator? op,
        Derivation? left, Derivation? right, Derivation? body)
    {
        Name = name;
        Literal = literal;
        IsLiteral = isLiteral;
        Operator = op;
        Left = left;
        Right = right;
        Body = body;
    }

    /// <summary>Gets the name this reads or binds.</summary>
    public string? Name { get; }

    public long Literal { get; }

    public bool IsLiteral { get; }

    public DerivationOperator? Operator { get; }

    /// <summary>Gets the left operand or the value of a binding.</summary>
    public Derivation? Left { get; }

    public Derivation? Right { get; }

    /// <summary>Gets the scope of a binding.</summary>
    public Derivation? Body { get; }

    public bool IsBinding => Body is not null;

    public static Derivation Reads(string name)
    {
        return new Derivation(name, 0, false, null, null, null, null);
    }

    public static Derivation Constant(long word)
    {
        return new Derivation(null, word, true, null, null, null, null);
    }

    public static Derivation Of(
        DerivationOperator op, Derivation left, Derivation right)
    {
        return new Derivation(null, 0, false, op, left, right, null);
    }

    /// <summary>Binds a name to a derivation that is computed once.</summary>
    public static Derivation Naming(
        string name, Derivation value, Derivation body)
    {
        return new Derivation(name, 0, false, null, value, null, body);
    }
}
