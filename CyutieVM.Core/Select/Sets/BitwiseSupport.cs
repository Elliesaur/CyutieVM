namespace CyutieVM.Core.Select.Sets;

/// <summary>Describes what a set's bitwise operations can compute.</summary>
internal static class BitwiseSupport
{
    private const int FirstWord = 0b1100;

    private const int SecondWord = 0b1010;

    public const int Functions = 16;

    /// <summary>Finds the shortest expression for every function of two bits a set can compute.</summary>
    public static IReadOnlyDictionary<int, SetTerm> Of(SetDefinition set)
    {
        var operations = set.Operations
            .Where(operation => operation.Group == OperationGroup.Bitwise)
            .ToList();

        Dictionary<int, SetTerm> found = new()
        {
            [FirstWord] = SetTerm.Reads(true),
            [SecondWord] = SetTerm.Reads(false)
        };

        while (found.Count < Functions)
        {
            var grown = false;
            foreach (var (_, left) in found.ToList())
            foreach (var (_, right) in found.ToList())
            foreach (var operation in operations)
            {
                var term = SetTerm.Of(operation, left, right);
                if (!found.TryAdd(TableOf(term), term)) continue;

                grown = true;
            }

            if (!grown) break;
        }

        return found;
    }

    private static int TableOf(SetTerm term)
    {
        var table = 0;
        if (term.Apply(0, 0) != 0) table |= 1 << 0;
        if (term.Apply(0, ulong.MaxValue) != 0) table |= 1 << 1;
        if (term.Apply(ulong.MaxValue, 0) != 0) table |= 1 << 2;
        if (term.Apply(ulong.MaxValue, ulong.MaxValue) != 0) table |= 1 << 3;

        return table;
    }
}
