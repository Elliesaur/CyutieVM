namespace CyutieVM.Core.Select.Sets;

internal sealed class SetDefinition
{
    public SetDefinition(string name, IReadOnlyList<OperationDefinition> operations)
    {
        Name = name;
        Operations = operations;
    }

    public string Name { get; }

    public IReadOnlyList<OperationDefinition> Operations { get; }

    public SetDefinition With(IReadOnlyList<OperationDefinition> more)
    {
        return more.Count == 0 ? this : new SetDefinition(Name, [.. Operations, .. more]);
    }

    /// <summary>Returns why this set cannot be emitted through or <c>null</c> if it can.</summary>
    public string? GetNotEmittableReason()
    {
        foreach (var group in Enum.GetValues<OperationGroup>())
            if (!Operations.Any(operation => operation.Group == group))
                return $"the set has nothing in the {GroupName(group)} group and {Needs(group)}";

        if (!Complete())
            return "the set's bitwise operations do not reach every function of two bits and some expression is beyond "
                   + "any combination of them";

        foreach (var role in (OperationRole[])[OperationRole.Move, OperationRole.Clear, OperationRole.FlagSetter])
            if (!Operations.Any(operation => operation.Roles.HasFlag(role)))
                return $"the set describes nothing that can {Spend(role)} and a backend has no way to write one";

        var decided = BranchSupport.Of(this);
        var undecided = BranchSenses.All.Where(sense => !decided.ContainsKey(sense)).ToList();
        if (undecided.Count > 0)
            return "the set's jumps cannot decide a branch taken on "
                   + string.Join(", ", undecided.Select(BranchSenses.NameOf))
                   + " and a two way branch on one cannot be expressed";

        return null;
    }

    private bool Complete()
    {
        return BitwiseSupport.Of(this).Count == BitwiseSupport.Functions;
    }

    private static string GroupName(OperationGroup group)
    {
        return group switch
        {
            OperationGroup.Bitwise => "bitwise",
            OperationGroup.Arithmetic => "arithmetic",
            OperationGroup.BitMovement => "bit movement",
            OperationGroup.Conditional => "conditional",
            OperationGroup.External => "external call",
            _ => group.ToString()
        };
    }

    private static string Needs(OperationGroup group)
    {
        return group switch
        {
            OperationGroup.Bitwise => "nothing else computes a bit from its own position",
            OperationGroup.Arithmetic => "nothing else propagates information from one bit position to "
                                        + "the next",
            OperationGroup.BitMovement => "addition reaches only upward and cannot write the right shift that this "
                                          + "representation has as an operation of its own",
            OperationGroup.Conditional => "no computed word transfers control",
            OperationGroup.External => "nothing else leaves the program for the host",
            _ => $"the {group} group is required"
        };
    }

    private static string Spend(OperationRole role)
    {
        return role switch
        {
            OperationRole.Move => "write one value to a cleared destination",
            OperationRole.Clear => "leave a destination holding nothing",
            OperationRole.FlagSetter => "leave the flags a branch reads",
            _ => $"fill the {role} role"
        };
    }
}
