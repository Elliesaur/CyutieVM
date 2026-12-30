namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Appends an operation after a final invocation so that no program ends on one.</summary>
internal static class ReturningCalls
{
    private const int WordBits = 64;

    private static readonly MeaningType Word = new(WordBits, false, false, false);

    public static IReadOnlyList<MeaningOp> After(IReadOnlyList<MeaningOp> operations, Func<int> mint)
    {
        if (operations.Count == 0 || operations[^1].Effect is not MeaningEffect.Invoke) return operations;

        var invocation = operations[^1];

        return
        [
            .. operations.Take(operations.Count - 1),
            new MeaningOp
            {
                Effect = invocation.Effect,
                Operands = invocation.Operands,
                Result = invocation.Result,
                Callee = invocation.Callee,
                EnteredBy = invocation.EnteredBy,
                Relation = invocation.Relation,
                ReadsSigned = invocation.ReadsSigned,
                HostCall = invocation.HostCall,
                HostObjectArguments = invocation.HostObjectArguments,
                ReturnsHostValue = invocation.ReturnsHostValue,
                LocatableArguments = invocation.LocatableArguments,
                LocatableResult = invocation.LocatableResult,
                CanFault = invocation.CanFault,
                Handler = invocation.Handler,
                EnclosingRegion = invocation.EnclosingRegion,
                Resumption = invocation.Resumption,
                Enters = invocation.Enters,
                Control = MeaningControl.None
            },
            new MeaningOp
            {
                Effect = MeaningEffect.Convert,
                Operands = [new MeaningValue(mint(), Word, 0)],
                Result = new MeaningValue(mint(), LifetimeClass.Temporary, Word),
                ConvertsTo = Word,
                EnclosingRegion = invocation.EnclosingRegion,
                Control = invocation.Control
            }
        ];
    }
}
