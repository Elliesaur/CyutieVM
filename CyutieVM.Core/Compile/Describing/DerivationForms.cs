using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Describing;

/// <summary>Rewrites a derivation into an equal one chosen by the build seed.</summary>
internal static class DerivationForms
{
    public static Derivation Choose(Derivation expression, ulong seed)
    {
        var state = Key.Derive(seed, 10);

        return Rewrite(expression, ref state, seed);
    }

    private static Derivation Rewrite(
        Derivation expression, ref ulong state, ulong seed)
    {
        if (expression.IsLiteral || expression.Operator is null && !expression.IsBinding) return expression;

        if (expression.IsBinding)
        {
            var value = Rewrite(expression.Left!, ref state, seed);
            var body = Rewrite(expression.Body!, ref state, seed);

            return Derivation.Naming(expression.Name!, value, body);
        }

        var op = expression.Operator!.Value;

        // The shift distance is not rewritten because that would add work on the hottest path of a cell.
        if (op is DerivationOperator.ShiftLeft or DerivationOperator.ShiftRightUnsigned)
            return Derivation.Of(op, Rewrite(expression.Left!, ref state, seed), expression.Right!);

        var left = Rewrite(expression.Left!, ref state, seed);
        var right = Rewrite(expression.Right!, ref state, seed);

        state = Key.Derive(state, 11);
        if ((state & 2) != 0) (left, right) = (right, left);

        // Only an addition lets a chosen value go in on one side and come out on the other.
        state = Key.Derive(state, 12);
        if (op == DerivationOperator.Add && (state & 4) != 0)
        {
            var carried = unchecked((long)Key.Derive(state, 13));

            return Derivation.Of(
                DerivationOperator.Add,
                Derivation.Of(DerivationOperator.Add, left, Derivation.Constant(carried)),
                Derivation.Of(DerivationOperator.Add, right, Derivation.Constant(unchecked(-carried))));
        }

        return Derivation.Of(op, left, right);
    }
}
