using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Lift;

// The engine raises these faults before the host would because a host fault reaches no receiver of the program.
internal sealed partial class MeaningAssembler
{
    private void Divided(
        int index,
        LiftedStretch stretch,
        ENode node,
        Dictionary<ENode, MeaningValue> values,
        OperatorMeaning meaning,
        bool promoted)
    {
        var operands = Operands(stretch, node, values, out _);
        if (operands.Count != 2)
            throw new MeaningLiftRefusal(
                $"The division {node.Op} reads a dividend and a divisor but this one reads {operands.Count} operands.");

        var dividend = operands[0];
        var divisor = operands[1];
        if (!Fixed(divisor) || divisor.Bits == 0)
            Add(index, Raising(
                stretch,
                SynthesizedFault.DivideByZero,
                Related(index, MeaningRelation.Equal, divisor, Nothing(divisor.Type))));

        if (meaning.ReadsSigned)
        {
            var most = MostNegative(node);
            if ((!Fixed(divisor) || divisor.Bits == -1) && (!Fixed(dividend) || dividend.Bits == most))
                Add(index, Raising(
                    stretch,
                    SynthesizedFault.Overflow,
                    [
                        .. Related(index, MeaningRelation.Equal, dividend, MakeConstant(most)),
                        .. Related(index, MeaningRelation.Equal, divisor, MakeConstant(-1))
                    ]));
        }

        Operation(index, stretch, node, values, meaning, promoted);
    }

    private void Overflowing(
        int index,
        LiftedStretch stretch,
        ENode node,
        Dictionary<ENode, MeaningValue> values,
        OperatorMeaning meaning,
        bool promoted)
    {
        var operands = Operands(stretch, node, values, out _);
        if (operands.Count != 2)
            throw new MeaningLiftRefusal(
                $"The checked {node.Op} reads two operands but this one reads {operands.Count}.");

        var effect = meaning.Effect
                     ?? throw new MeaningLiftRefusal($"The operator {node.Op} became an operation of no effect.");

        var result = NewValue(promoted ? LifetimeClass.Activation : LifetimeClass.Temporary, Word);
        Add(index, new Draft
        {
            Effect = effect, Operands = operands, Result = result, ReadsSigned = meaning.ReadsSigned
        });

        var fits = node.Aux switch
        {
            32 => Narrowly(index, result),
            64 when effect is MeaningEffect.Multiply => Product(index, stretch, operands[0], operands[1], result),
            64 => SignPreserved(index, effect, operands[0], operands[1], result),
            _ => throw new MeaningLiftRefusal($"The checked {node.Op} has an unsupported width of {node.Aux} bits.")
        };

        Add(index, Raising(stretch, SynthesizedFault.Overflow, fits));
        Bind(index, node, values, result);
    }

    private IReadOnlyList<Edge> Narrowly(int index, MeaningValue result)
    {
        var narrowed = NewValue(LifetimeClass.Temporary, new MeaningType(32, true, false, false));
        Add(index, new Draft
        {
            Effect = MeaningEffect.Convert, Operands = [result], Result = narrowed, ConvertsTo = narrowed.Type
        });

        return Related(index, MeaningRelation.NotEqual, narrowed, result);
    }

    private IReadOnlyList<Edge> SignPreserved(
        int index, MeaningEffect effect, MeaningValue left, MeaningValue right, MeaningValue result)
    {
        var turned = effect switch
        {
            MeaningEffect.Add => Computed(
                index,
                MeaningEffect.And,
                Computed(index, MeaningEffect.Xor, left, result),
                Computed(index, MeaningEffect.Xor, right, result)),
            MeaningEffect.Subtract => Computed(
                index,
                MeaningEffect.And,
                Computed(index, MeaningEffect.Xor, left, right),
                Computed(index, MeaningEffect.Xor, left, result)),
            _ => throw new MeaningLiftRefusal($"A checked {effect} has no sign to preserve.")
        };

        return Related(index, MeaningRelation.Less, turned, Nothing(Word), readsSigned: true);
    }

    private IReadOnlyList<Edge> Product(
        int index, LiftedStretch stretch, MeaningValue left, MeaningValue right, MeaningValue result)
    {
        Add(index, Raising(
            stretch,
            SynthesizedFault.Overflow,
            [
                .. Related(index, MeaningRelation.Equal, left, MakeConstant(-1)),
                .. Related(index, MeaningRelation.Equal, right, MakeConstant(long.MinValue))
            ]));

        var nothing = Flagged(index, MeaningRelation.Equal, left, Nothing(Word), false);
        var divisor = Computed(index, MeaningEffect.Or, left, nothing);
        var quotient = Computed(index, MeaningEffect.Divide, result, divisor, readsSigned: true);

        return
        [
            .. Related(index, MeaningRelation.NotEqual, left, Nothing(Word)),
            .. Related(index, MeaningRelation.NotEqual, quotient, right)
        ];
    }

    private MeaningValue Computed(
        int index, MeaningEffect effect, MeaningValue left, MeaningValue right, bool readsSigned = false)
    {
        var result = NewValue(LifetimeClass.Temporary, Word);
        Add(index, new Draft
        {
            Effect = effect, Operands = [left, right], Result = result, ReadsSigned = readsSigned
        });

        return result;
    }

    private Draft Raising(LiftedStretch stretch, SynthesizedFault fault, IReadOnlyList<Edge> skipped)
    {
        return new Draft
        {
            Effect = MeaningEffect.Raise,
            Operands = [Named(NamedFaults.Raised(fault, _faults))],
            CanFault = true,
            Handler = stretch.Accepted,
            Edges = skipped
        };
    }

    private static long MostNegative(ENode node)
    {
        return node.Aux switch
        {
            32 => int.MinValue,
            64 => long.MinValue,
            _ => throw new MeaningLiftRefusal($"The signed {node.Op} has an unsupported width of {node.Aux} bits.")
        };
    }

    private static bool Fixed(MeaningValue value)
    {
        return value.Lifetime is LifetimeClass.Constant;
    }

    private MeaningValue MakeConstant(long bits)
    {
        return new MeaningValue(_next++, Word, bits);
    }
}
