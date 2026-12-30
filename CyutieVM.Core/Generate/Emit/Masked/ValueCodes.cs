using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>Chooses the code each value of a program is stored in.</summary>
internal sealed class ValueCodes
{
    private readonly Dictionary<MeaningValue, List<MeaningOp>> _writes = [];
    private readonly Dictionary<MeaningValue, List<MeaningOp>> _reads = [];
    private readonly HashSet<MeaningValue> _numbers;

    private ValueCodes(MeaningProgram program)
    {
        HashSet<MeaningValue> shared = [.. program.Parameters, .. program.Reaches];
        foreach (var operation in program.Operations)
        {
            if (operation.Result is { Type.IsReference: false } result && !shared.Contains(result))
                Of(_writes, result).Add(operation);

            foreach (var operand in operation.Operands) Of(_reads, operand).Add(operation);
        }

        _numbers = [.. _writes.Keys];
    }

    /// <summary>
    ///     Returns the code of every value that has one. An engine that collects memory gives possible addresses no
    ///     code.
    /// </summary>
    public static IReadOnlyDictionary<MeaningValue, ValueCode> Of(MeaningProgram program, bool collects, ulong seed)
    {
        var codes = new ValueCodes(program);
        if (collects) codes.DropAddresses();

        return codes._numbers.ToDictionary(
            value => value,
            value => new ValueCode(
                SeededRandom.Hash(seed, $"code/{program.Id}/{value.Id}") | 1UL, codes.IsArithmetic(value)));
    }

    private static List<MeaningOp> Of(Dictionary<MeaningValue, List<MeaningOp>> operations, MeaningValue value)
    {
        if (!operations.TryGetValue(value, out var found)) operations[value] = found = [];

        return found;
    }

    private void DropAddresses()
    {
        bool changed;
        do
        {
            changed = _numbers.RemoveWhere(value => !_writes[value].TrueForAll(WritesNumber)) > 0;
        } while (changed);
    }

    private bool WritesNumber(MeaningOp operation)
    {
        return operation.Effect switch
        {
            MeaningEffect.Multiply or MeaningEffect.Divide or MeaningEffect.Remainder or MeaningEffect.Complement
                or MeaningEffect.ShiftLeft or MeaningEffect.ShiftRight or MeaningEffect.Compare => true,

            // An address with a tag on it is made with a constant.
            MeaningEffect.And or MeaningEffect.Or or MeaningEffect.Xor =>
                operation.Operands.All(IsNumber) || !operation.Operands.Any(IsConstant),

            MeaningEffect.Add or MeaningEffect.Subtract or MeaningEffect.Select or MeaningEffect.Convert
                or MeaningEffect.Write => operation.Operands.All(IsNumber),

            _ => false
        };
    }

    /// <summary>Returns whether a value is only written and read by arithmetic that an offset passes through.</summary>
    private bool IsArithmetic(MeaningValue value)
    {
        return _writes[value].TrueForAll(IsOffsetable)
               && _reads.TryGetValue(value, out var reads)
               && reads.TrueForAll(operation => IsOffsetable(operation)
                                                || operation.Relation is MeaningRelation.Equal
                                                    or MeaningRelation.NotEqual);
    }

    private static bool IsOffsetable(MeaningOp operation)
    {
        return operation.Effect is MeaningEffect.Add or MeaningEffect.Subtract or MeaningEffect.Multiply;
    }

    private bool IsNumber(MeaningValue value)
    {
        return IsConstant(value) || _numbers.Contains(value);
    }

    private static bool IsConstant(MeaningValue value)
    {
        return value is { Lifetime: LifetimeClass.Constant, Program: null, Pooled: false, Addressed: null };
    }
}
