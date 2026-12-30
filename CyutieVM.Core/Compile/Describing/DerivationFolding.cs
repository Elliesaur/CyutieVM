namespace CyutieVM.Core.Compile.Describing;

/// <summary>Folds the parts of a derivation whose inputs the caller already knows.</summary>
internal static class DerivationFolding
{
    public static Derivation Fold(
        Derivation expression, IReadOnlyDictionary<string, ulong> known)
    {
        return Work(expression, new Dictionary<string, ulong>(known, StringComparer.Ordinal));
    }

    private static Derivation Work(Derivation expression, Dictionary<string, ulong> known)
    {
        if (expression.IsLiteral) return expression;

        if (expression.IsBinding)
        {
            var value = Work(expression.Left!, known);

            // A binding with a known value is dropped and its body reads the constant.
            if (value.IsLiteral)
            {
                var shadowed = known.TryGetValue(expression.Name!, out var earlier) ? earlier : (ulong?)null;
                known[expression.Name!] = unchecked((ulong)value.Literal);

                var settled = Work(expression.Body!, known);

                if (shadowed is { } held) known[expression.Name!] = held;
                else known.Remove(expression.Name!);

                return settled;
            }

            // This binding shadows any value the caller knows under the same name.
            var hidden = known.Remove(expression.Name!, out var was);
            var body = Work(expression.Body!, known);
            if (hidden) known[expression.Name!] = was;

            return Derivation.Naming(expression.Name!, value, body);
        }

        if (expression.Name is { } named)
            return known.TryGetValue(named, out var word)
                ? Derivation.Constant(unchecked((long)word))
                : expression;

        var left = Work(expression.Left!, known);
        var right = Work(expression.Right!, known);

        if (!left.IsLiteral || !right.IsLiteral)
            return Derivation.Of(expression.Operator!.Value, left, right);

        return Derivation.Constant(unchecked((long)ExpressionEvaluation.Apply(
            Derivation.Of(expression.Operator!.Value, left, right),
            new Dictionary<string, ulong>(StringComparer.Ordinal))));
    }
}
