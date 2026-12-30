namespace CyutieVM.Core.Passes.Analyses;

/// <summary>The one value that every source of a phi agrees on or the fact that they disagree.</summary>
internal readonly struct AgreementFact<TValue>
{
    private AgreementFact(AgreementState state, TValue value)
    {
        State = state;
        Value = value;
    }

    public static AgreementFact<TValue> Unreached => new(AgreementState.Unreached, default!);

    public static AgreementFact<TValue> Conflict => new(AgreementState.Conflict, default!);

    public AgreementState State { get; }

    /// <summary>Gets the agreed value. It is valid only when <see cref="State" /> is known.</summary>
    public TValue Value { get; }

    public static AgreementFact<TValue> Known(TValue value)
    {
        return new AgreementFact<TValue>(AgreementState.Known, value);
    }

    public AgreementFact<TValue> Meet(AgreementFact<TValue> other)
    {
        if (State == AgreementState.Unreached) return other;
        if (other.State == AgreementState.Unreached) return this;

        return State == AgreementState.Known
               && other.State == AgreementState.Known
               && EqualityComparer<TValue>.Default.Equals(Value, other.Value)
            ? this
            : Conflict;
    }

    public bool Equals(AgreementFact<TValue> other)
    {
        return State == other.State
               && (State != AgreementState.Known || EqualityComparer<TValue>.Default.Equals(Value, other.Value));
    }

    public override string ToString()
    {
        return State == AgreementState.Known ? $"Known({Value})" : State.ToString();
    }
}
