using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives every body of a finished module that declares no region a fault region of its own.</summary>
internal static class ModuleRegionWrap
{
    public static int Wrap(ModuleDefinition module, IReadOnlyCollection<TypeDefinition> engine)
    {
        var routines = TailCalls.Engine([.. engine.SelfAndNested()]);
        var laid = 0;
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (IsWrappable(method, routines) && BodyRegionWrap.Wrap(method))
                laid++;

        return laid;
    }

    private static bool IsWrappable(MethodDefinition method, IReadOnlySet<MethodDefinition> routines)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return false;
        if (TailCalls.Chains(method, routines)) return false;

        foreach (var instruction in body.Instructions)
            if (instruction.OpCode.Code is CilCode.Tailcall or CilCode.Localloc)
                return false;

        return true;
    }
}
