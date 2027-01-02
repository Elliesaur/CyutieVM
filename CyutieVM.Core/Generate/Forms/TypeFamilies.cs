using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>The groups of types that share a base type or an interface. The largest group is first.</summary>
internal sealed class TypeFamilies
{
    private const int LeastMembers = 2;

    private readonly Dictionary<string, int> _positions = new(StringComparer.Ordinal);

    public TypeFamilies(IEnumerable<IReadOnlyList<int>> groups)
    {
        List<IReadOnlyList<int>> members = [];
        var ordered = groups
            .Where(group => group.Count >= LeastMembers)
            .Select(group => (Members: group, Text: TextOf(group)))
            .OrderByDescending(group => group.Members.Count)
            .ThenBy(group => group.Text, StringComparer.Ordinal);

        foreach (var (group, text) in ordered)
            if (_positions.TryAdd(text, members.Count))
                members.Add(group);

        Members = members;
        Print = string.Join(";", members.Select(TextOf));
    }

    public static TypeFamilies None { get; } = new([]);

    /// <summary>Gets the ids of the types in each group in ascending order.</summary>
    public IReadOnlyList<IReadOnlyList<int>> Members { get; }

    public string Print { get; }

    public static TypeFamilies Of(IReadOnlyDictionary<TypeDefinition, TypeShape> shapes)
    {
        Dictionary<string, List<int>> groups = new(StringComparer.Ordinal);
        foreach (var (type, shape) in shapes)
        {
            if (!shape.Layout.IsPolymorphic || type.IsInterface) continue;

            HashSet<string> above = new(StringComparer.Ordinal);
            CollectAbove(type, above);
            foreach (var name in above)
            {
                if (!groups.TryGetValue(name, out var group)) groups[name] = group = [];

                group.Add(shape.TypeId);
            }
        }

        foreach (var group in groups.Values) group.Sort();

        return new TypeFamilies(groups.Values);
    }

    /// <summary>Returns the position of the group with exactly these types or null.</summary>
    public int? Find(IReadOnlyList<int> types)
    {
        return _positions.TryGetValue(TextOf(types), out var position) ? position : null;
    }

    private static void CollectAbove(ITypeDefOrRef type, HashSet<string> above)
    {
        // Every object passes a test against the root and no test asks it.
        if (type.IsTypeOf("System", "Object")) return;
        if (!above.Add(type.FullName) || type is not TypeDefinition declared) return;

        if (declared.BaseType is { } parent) CollectAbove(parent, above);
        foreach (var implementation in declared.Interfaces)
            if (implementation.Interface is { } contract)
                CollectAbove(contract, above);
    }

    private static string TextOf(IReadOnlyList<int> types)
    {
        return string.Join(",", types);
    }
}
