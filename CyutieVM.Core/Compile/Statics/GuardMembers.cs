using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Statics;

/// <summary>
///     The guard field, fault field and run helper of each guarded type, shared by every instrumentation of a build.
/// </summary>
internal sealed class GuardMembers
{
    private readonly Dictionary<TypeDefinition, GuardParts> _parts = new(ReferenceEqualityComparer.Instance);

    public (FieldDefinition Field, FieldDefinition Fault, MethodDefinition Helper) For(
        TypeDefinition type,
        int guard,
        MethodDefinition cctor,
        Func<FieldDefinition> field,
        Func<FieldDefinition> fault,
        Func<FieldDefinition, FieldDefinition, MethodDefinition> helper)
    {
        if (_parts.TryGetValue(type, out var given) && given.Guard == guard && ReferenceEquals(given.Cctor, cctor))
            return (given.Field, given.Fault, given.Helper);

        var made = field();
        var faulted = fault();
        var run = helper(made, faulted);
        _parts[type] = new GuardParts(guard, cctor, made, faulted, run);

        return (made, faulted, run);
    }

    private sealed record GuardParts(
        int Guard, MethodDefinition Cctor, FieldDefinition Field, FieldDefinition Fault, MethodDefinition Helper);
}
