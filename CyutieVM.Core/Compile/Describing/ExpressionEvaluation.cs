namespace CyutieVM.Core.Compile.Describing;

internal static class ExpressionEvaluation
{
    public static ulong Apply(Derivation expression, IReadOnlyDictionary<string, ulong> inputs)
    {
        return Work(expression, new Dictionary<string, ulong>(inputs, StringComparer.Ordinal));
    }

    private static ulong Work(Derivation expression, Dictionary<string, ulong> bound)
    {
        if (expression.IsLiteral) return unchecked((ulong)expression.Literal);

        if (expression.IsBinding)
        {
            var value = Work(expression.Left!, bound);
            var shadowed = bound.TryGetValue(expression.Name!, out var earlier) ? earlier : (ulong?)null;
            bound[expression.Name!] = value;

            var result = Work(expression.Body!, bound);

            if (shadowed is { } held) bound[expression.Name!] = held;
            else bound.Remove(expression.Name!);

            return result;
        }

        if (expression.Name is { } named)
            return bound.TryGetValue(named, out var read)
                ? read
                : throw new NotSupportedException(
                    $"The derivation reads '{named}' but nothing binds it.");

        var left = Work(expression.Left!, bound);
        var right = Work(expression.Right!, bound);

        return expression.Operator!.Value switch
        {
            DerivationOperator.Add => unchecked(left + right),
            DerivationOperator.Multiply => unchecked(left * right),
            DerivationOperator.Xor => left ^ right,
            DerivationOperator.And => left & right,
            DerivationOperator.Or => left | right,
            DerivationOperator.ShiftLeft => left << (int)(right & 63),
            DerivationOperator.ShiftRightUnsigned => left >> (int)(right & 63),
            _ => throw new NotSupportedException($"No arithmetic is described for {expression.Operator}.")
        };
    }
}
