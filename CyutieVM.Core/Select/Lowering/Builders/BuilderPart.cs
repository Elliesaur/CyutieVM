using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Lowering.Builders;

internal sealed class BuilderPart
{
    /// <summary>The most cells a boolean may take.</summary>
    internal const int TruthMost = 5;

    private BuilderPart(
        BuilderPartKind kind, int most, char[]? written, long run, EClassId? value, bool signed)
    {
        Kind = kind;
        Most = most;
        Written = written;
        Run = run;
        Value = value;
        Signed = signed;
    }

    internal BuilderPartKind Kind { get; }

    internal int Most { get; }

    /// <summary>Gets the characters the part writes if this compile resolved them.</summary>
    internal char[]? Written { get; }

    /// <summary>Gets the address of the literal the part copies.</summary>
    internal long Run { get; }

    /// <summary>Gets the class that determines what the run contains.</summary>
    internal EClassId? Value { get; }

    /// <summary>Gets whether a number may open with a sign.</summary>
    internal bool Signed { get; }

    internal bool TakesAllCells => Kind is BuilderPartKind.Settled or BuilderPartKind.Literal
        or BuilderPartKind.Character;

    internal static BuilderPart Resolved(char[] written)
    {
        return new BuilderPart(BuilderPartKind.Settled, written.Length, written, 0, null, false);
    }

    internal static BuilderPart Literal(long run, int length)
    {
        return new BuilderPart(BuilderPartKind.Literal, length, null, run, null, false);
    }

    internal static BuilderPart Character(EClassId value)
    {
        return new BuilderPart(BuilderPartKind.Character, 1, null, 0, value, false);
    }

    internal static BuilderPart Number(EClassId value, int most, bool signed)
    {
        return new BuilderPart(BuilderPartKind.Number, most, null, 0, value, signed);
    }

    internal static BuilderPart Truth(EClassId value)
    {
        return new BuilderPart(BuilderPartKind.Truth, TruthMost, null, 0, value, false);
    }
}
