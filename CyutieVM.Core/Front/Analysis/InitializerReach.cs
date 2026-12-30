using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>Finds the methods that a type initializer reaches.</summary>
internal static class InitializerReach
{
    public static HashSet<MethodDefinition> Of(IEnumerable<MethodDefinition> methods)
    {
        HashSet<MethodDefinition> reached = [];
        var pending = new Stack<MethodDefinition>(
            methods.Where(method => method is { IsConstructor: true, IsStatic: true }));
        while (pending.TryPop(out var method))
        {
            if (!reached.Add(method) || method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition callee)
                    pending.Push(callee);
        }

        return reached;
    }
}
