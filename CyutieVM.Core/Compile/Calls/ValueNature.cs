using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>The proven concrete type, reference kind and nullability of an SSA value.</summary>
internal readonly struct ValueNature
{
    public ValueNature(
        AgreementFact<int> type, AgreementFact<ReferenceKind> kind, bool onlyNull = false, bool mayBeNull = true)
    {
        Type = type;
        Kind = kind;
        OnlyNull = onlyNull;
        MayBeNull = mayBeNull;
    }

    public static ValueNature Unreached =>
        new(AgreementFact<int>.Unreached, AgreementFact<ReferenceKind>.Unreached, true, false);

    /// <summary>Gets the nature of a value that proves nothing.</summary>
    public static ValueNature Nothing => new(AgreementFact<int>.Conflict, AgreementFact<ReferenceKind>.Conflict);

    public static ValueNature Null => new(AgreementFact<int>.Conflict, AgreementFact<ReferenceKind>.Conflict, true);

    public AgreementFact<int> Type { get; }

    public AgreementFact<ReferenceKind> Kind { get; }

    public bool OnlyNull { get; }

    public bool MayBeNull { get; }

    private bool IsNullReference => OnlyNull && Type.State == AgreementState.Conflict;

    public static ValueNature Of(int? typeId, ReferenceKind kind, bool mayBeNull = true)
    {
        return new ValueNature(
            typeId is { } known ? AgreementFact<int>.Known(known) : AgreementFact<int>.Conflict,
            kind != ReferenceKind.Unknown ? AgreementFact<ReferenceKind>.Known(kind) : AgreementFact<ReferenceKind>.Conflict,
            false,
            mayBeNull);
    }

    /// <summary>Treats the value as an object of the host when its kind is unproven.</summary>
    public ValueNature HeldByHost()
    {
        return Kind.State == AgreementState.Known
            ? this
            : new ValueNature(Type, AgreementFact<ReferenceKind>.Known(ReferenceKind.Handle), OnlyNull, MayBeNull);
    }

    public ValueNature WithNullness(bool onlyNull, bool mayBeNull)
    {
        return new ValueNature(Type, Kind, onlyNull, mayBeNull);
    }

    /// <summary>Merges two natures. The null reference agrees with any type.</summary>
    public ValueNature Meet(ValueNature other)
    {
        var type = IsNullReference ? other.Type : other.IsNullReference ? Type : Type.Meet(other.Type);

        return new ValueNature(
            type, Kind.Meet(other.Kind), OnlyNull && other.OnlyNull, MayBeNull || other.MayBeNull);
    }

    public bool Equals(ValueNature other)
    {
        return Type.Equals(other.Type) && Kind.Equals(other.Kind)
                                       && OnlyNull == other.OnlyNull && MayBeNull == other.MayBeNull;
    }

    public override string ToString()
    {
        return $"type {Type}, kind {Kind}, {(OnlyNull ? "null" : MayBeNull ? "maybe null" : "not null")}";
    }
}
