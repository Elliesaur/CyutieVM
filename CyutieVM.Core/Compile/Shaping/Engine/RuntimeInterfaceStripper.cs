using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Removes the interface implementations the injected copy declares on its own interfaces.</summary>
internal sealed class RuntimeInterfaceStripper : IProtectionStage
{
    public string Name => "interface stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Strip(injected);
        return injected;
    }

    public static int Strip(IReadOnlyList<TypeDefinition> injected)
    {
        var all = injected.SelfAndNested().ToList();
        var owned = new HashSet<TypeDefinition>(all, ReferenceEqualityComparer.Instance);
        var dropped = 0;

        foreach (var type in all)
            for (var i = type.Interfaces.Count - 1; i >= 0; i--)
            {
                if (type.Interfaces[i].Interface is not TypeDefinition declared) continue;
                if (!owned.Contains(declared) || !declared.IsInterface) continue;

                type.Interfaces.RemoveAt(i);
                Unbind(type, declared);
                dropped++;
            }

        return dropped;
    }

    private static void Unbind(TypeDefinition type, TypeDefinition declared)
    {
        var comparer = new SignatureComparer();

        foreach (var required in declared.Methods)
        foreach (var candidate in type.Methods)
        {
            if (!candidate.IsVirtual || !candidate.IsNewSlot || !candidate.IsFinal) continue;
            if (candidate.Name != required.Name) continue;
            if (candidate.Signature is not { } own || required.Signature is not { } wanted) continue;
            if (!comparer.Equals(own, wanted)) continue;

            candidate.Attributes &= ~(MethodAttributes.Virtual
                                      | MethodAttributes.NewSlot
                                      | MethodAttributes.Final);
        }
    }
}
