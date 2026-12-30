using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Reads the methods of a compile that only the host can call.</summary>
internal static class HostEnteredMethods
{
    public static IReadOnlySet<MethodDefinition> In(IReadOnlyList<MethodDefinition> methods)
    {
        var entered = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var compiled = new HashSet<MethodDefinition>(methods, ReferenceEqualityComparer.Instance);
        var modules = new HashSet<ModuleDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var method in methods)
            if ((method as IModuleProvider)?.ContextModule is { } module)
                modules.Add(module);

        // The runtime calls the entry point with values the host made.
        foreach (var module in modules)
            if (module.ManagedEntryPointMethod is { } entry && compiled.Contains(entry))
                entered.Add(entry);

        foreach (var method in methods)
            if (EntryTrampolineRewrite.IsTrampoline(method))
                entered.Add(method);

        foreach (var module in modules)
        foreach (var type in module.GetAllTypes())
        foreach (var implementation in type.MethodImplementations)
        {
            if (implementation.Body is not MethodDefinition body) continue;
            if (!compiled.Contains(body)) continue;
            if (implementation.Declaration?.DeclaringType is not { } contract) continue;
            if (!DeclaredElsewhere(contract, module)) continue;

            entered.Add(body);
        }

        if (entered.Count == 0) return entered;

        foreach (var module in modules) entered.ExceptWith(Named(module));

        return entered;
    }

    private static bool DeclaredElsewhere(ITypeDefOrRef contract, ModuleDefinition module)
    {
        return contract.ResolveDefinition() is { IsInterface: true } definition
               && !ReferenceEquals((definition as IModuleProvider)?.ContextModule, module);
    }

    private static HashSet<MethodDefinition> Named(ModuleDefinition module)
    {
        var named = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            // A synthesized entry refers to the member it was written for. Counting it as a caller would disqualify
            // that member.
            if (StateMachineResumption.IsResumption(method) || EntryTrampolineRewrite.IsTrampoline(method)) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.OperandType is not CilOperandType.InlineMethod) continue;
                if (instruction.Operand is MethodDefinition target) named.Add(target);
            }
        }

        return named;
    }
}
