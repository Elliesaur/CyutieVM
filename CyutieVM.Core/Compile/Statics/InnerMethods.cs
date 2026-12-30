using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Statics;

/// <summary>Finds the methods of guarded types that no code outside their own type can reach.</summary>
internal static class InnerMethods
{
    public static HashSet<MethodDefinition> Of(ModuleDefinition module, IEnumerable<TypeDefinition> guarded)
    {
        var shared = GrantsInternals(module);
        var entry = module.ManagedEntryPointMethod;
        var candidates = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in guarded)
        {
            if (type.GenericParameters.Count > 0) continue;

            foreach (var method in type.Methods)
                if (IsCandidate(method, shared) && !ReferenceEquals(method, entry))
                    candidates.Add(method);
        }

        var inner = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        if (candidates.Count == 0) return inner;

        var outside = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var caller in type.Methods)
        {
            if (caller.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not MethodDefinition target || !candidates.Contains(target)) continue;

                if (instruction.OpCode.Code == CilCode.Call && ReferenceEquals(caller.DeclaringType, target.DeclaringType))
                    inner.Add(target);
                else
                    outside.Add(target);
            }
        }

        inner.ExceptWith(outside);

        return inner;
    }

    private static bool IsCandidate(MethodDefinition method, bool sharesInternals)
    {
        if (method is not { IsStatic: true, IsConstructor: false } || method.CilMethodBody is null) return false;
        if (method.GenericParameters.Count > 0) return false;

        return method.IsPrivate || (method.IsAssembly && !sharesInternals);
    }

    private static bool GrantsInternals(ModuleDefinition module)
    {
        return module.Assembly?.HasCustomAttribute("System.Runtime.CompilerServices", "InternalsVisibleToAttribute")
               == true;
    }
}
