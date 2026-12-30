using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Lift;

internal static class ThrownFaults
{
    /// <summary>Adds the faults a whole program names and their chains to the build's table.</summary>
    public static FaultChains In(FaultChains held, IEnumerable<MethodDefinition> methods)
    {
        SortedDictionary<string, IReadOnlyList<string>> found = new(StringComparer.Ordinal);
        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            // A clause's type is named even if nothing here raises it because a host member it calls may.
            foreach (var handler in body.ExceptionHandlers) Reached(found, handler.ExceptionType);

            foreach (var instruction in body.Instructions)
                if (instruction.OpCode.Code is CilCode.Newobj
                    && (instruction.Operand as IMethodDescriptor)?.DeclaringType is { } made)
                    Reached(found, made);
        }

        var chains = held;
        foreach (var chain in found.Values) chains = chains.Naming(chain);

        return chains;
    }

    private static void Reached(
        SortedDictionary<string, IReadOnlyList<string>> found, ITypeDescriptor? type)
    {
        if (type?.FullName is not { } named || found.ContainsKey(named)) return;
        if (!ExceptionTypeTable.DerivesFromException(type)) return;
        if (ExceptionTypeTable.ChainNamesOf(type) is not { } chain) return;

        found[named] = chain;
    }
}
