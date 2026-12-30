using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Finds the bodies that run while a type is still being constructed.</summary>
internal static class ConstructedBodies
{
    /// <summary>Returns the constructors, the type initializers and every body they call.</summary>
    public static IReadOnlySet<MethodDefinition> Reaching(IReadOnlyList<TypeDefinition> declared)
    {
        HashSet<MethodDefinition> reached = [];
        Queue<MethodDefinition> pending = [];

        foreach (var method in declared.SelectMany(type => type.Methods))
            if (method.IsConstructor && reached.Add(method))
                pending.Enqueue(method);

        while (pending.Count > 0)
        {
            if (pending.Dequeue().CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition callee && reached.Add(callee))
                    pending.Enqueue(callee);
        }

        return reached;
    }
}
