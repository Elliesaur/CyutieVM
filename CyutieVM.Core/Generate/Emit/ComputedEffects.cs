using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes the effects an API computes with and what each one reads.</summary>
internal static class ComputedEffects
{
    private static readonly int[] Computed = [32, 64];

    private static readonly int[] Converted = [8, 16, 32, 64];

    private static readonly Dictionary<MeaningEffect, int> Reads = new()
    {
        [MeaningEffect.Add] = 2,
        [MeaningEffect.Subtract] = 2,
        [MeaningEffect.Multiply] = 2,
        [MeaningEffect.Divide] = 2,
        [MeaningEffect.Remainder] = 2,
        [MeaningEffect.And] = 2,
        [MeaningEffect.Or] = 2,
        [MeaningEffect.Xor] = 2,
        [MeaningEffect.ShiftLeft] = 2,
        [MeaningEffect.ShiftRight] = 2,
        [MeaningEffect.Complement] = 1,
        [MeaningEffect.Select] = 3,
        [MeaningEffect.Convert] = 1
    };

    private static readonly MeaningEffect[] OverFloating =
    [
        MeaningEffect.Add, MeaningEffect.Subtract, MeaningEffect.Multiply, MeaningEffect.Divide,
        MeaningEffect.Remainder, MeaningEffect.Select, MeaningEffect.Convert
    ];

    public static void Assert(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        if (!Reads.TryGetValue(effect, out var reads))
            throw new EmissionException($"The engine does not compute with {effect} and no target declares one.");

        if (operands.Count != reads)
            throw new EmissionException(
                $"{effect} reads {reads} operands and this one declares {operands.Count}.");

        foreach (var operand in operands)
            if (operand is null)
                throw new ArgumentException($"An operand of this {effect} is null.", nameof(operands));

        if (type.IsFloating && !OverFloating.Contains(effect))
            throw new EmissionException($"{effect} does not read floating point values.");

        switch (effect)
        {
            case MeaningEffect.Convert:
                AssertConverts(type);

                return;

            case MeaningEffect.Select:
                AssertSelects(type, operands);

                return;

            case MeaningEffect.ShiftLeft:
            case MeaningEffect.ShiftRight:
                AssertShifts(effect, type, operands);

                return;

            default:
                AssertWidens(effect, type, operands);

                return;
        }
    }

    public static bool IsSignDependent(MeaningEffect effect)
    {
        return effect is MeaningEffect.Compare or MeaningEffect.Divide or MeaningEffect.Remainder
            or MeaningEffect.ShiftRight;
    }

    public static bool Faults(MeaningEffect effect)
    {
        return effect is MeaningEffect.Divide or MeaningEffect.Remainder or MeaningEffect.Invoke
            or MeaningEffect.Cross or MeaningEffect.Raise;
    }

    public static void AssertComparable(MeaningRelation relation, MeaningValue left, MeaningValue right)
    {
        if (!left.Type.Accepts(right.Type))
            throw new EmissionException(
                $"A relation reads two values of one type but these are {Named(left.Type)} and {Named(right.Type)}.");

        if (relation is MeaningRelation.Equal or MeaningRelation.NotEqual) return;

        if (left.Type.IsReference)
            throw new EmissionException(
                $"A relation of {relation} orders two numbers and a reference is not one.");

        if (left.Type.IsSigned != right.Type.IsSigned)
            throw new EmissionException(
                $"A relation of {relation} reads one signedness but these are "
                + $"{(left.Type.IsSigned ? "signed and unsigned" : "unsigned and signed")}.");
    }

    public static void AssertAddresses(MeaningEffect effect, MeaningValue value)
    {
        if (!value.Type.IsReference && !value.Type.IsFloating) return;

        throw new EmissionException(
            $"{effect} names a location by a whole number but this one reads {Named(value.Type)}.");
    }

    public static void AssertIsInteger(MeaningEffect effect, MeaningValue operand)
    {
        if (!operand.Type.IsReference && !operand.Type.IsFloating) return;

        throw new EmissionException(
            $"{effect} reads a condition as set or clear but this one reads {Named(operand.Type)}.");
    }

    private static void AssertConverts(MeaningType type)
    {
        if (type.IsReference)
            throw new EmissionException("A conversion returns a value and never a reference.");

        if (type.IsFloating) return;

        if (!Converted.Contains(type.Bits))
            throw new EmissionException(
                $"A conversion returns 8, 16, 32 or 64 bits and this one returns {type.Bits}.");
    }

    private static void AssertSelects(MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        AssertIsInteger(MeaningEffect.Select, operands[0]);

        for (var at = 1; at < operands.Count; at++)
            if (!operands[at].Type.Equals(type))
                throw new EmissionException(
                    $"A selection returns one of two values of its own type but operand {at} is "
                    + $"{Named(operands[at].Type)} where the result is {Named(type)}.");
    }

    private static void AssertShifts(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        AssertSupports(effect, type);
        AssertAgrees(effect, type, operands[0], 0);

        var distance = operands[1].Type;
        if (distance.IsReference || distance.IsFloating)
            throw new EmissionException($"A shift counts by a whole number and this one counts by {Named(distance)}.");
    }

    private static void AssertWidens(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands)
    {
        AssertSupports(effect, type);

        for (var at = 0; at < operands.Count; at++)
            AssertAgrees(effect, type, operands[at], at);
    }

    private static void AssertSupports(MeaningEffect effect, MeaningType type)
    {
        if (type.IsReference)
            throw new EmissionException($"{effect} returns a value and never a reference.");

        if (!type.IsFloating && !Computed.Contains(type.Bits))
            throw new EmissionException(
                $"The engine computes at 32 or 64 bits but this {effect} returns {type.Bits}. Convert a value of "
                + "another width before computing with it.");
    }

    private static void AssertAgrees(MeaningEffect effect, MeaningType type, MeaningValue operand, int at)
    {
        if (operand.Type.Bits == type.Bits
            && operand.Type.IsFloating == type.IsFloating
            && operand.Type.IsReference == type.IsReference)
            return;

        throw new EmissionException(
            $"{effect} reads operands of the type it returns but operand {at} is {Named(operand.Type)} where the "
            + $"result is {Named(type)}.");
    }

    private static string Named(MeaningType type)
    {
        if (type.IsReference) return "a reference";
        if (type.IsFloating) return $"{type.Bits} floating point bits";

        return $"{type.Bits} {(type.IsSigned ? "signed" : "unsigned")} bits";
    }
}
