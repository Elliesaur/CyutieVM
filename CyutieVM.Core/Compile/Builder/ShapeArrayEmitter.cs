using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Builder;

internal static class ShapeArrayEmitter
{
    /// <summary>Emits one shape per variant slot and leaves the array on the stack.</summary>
    internal static IReadOnlyList<MethodDefinition> Emit(
        ModuleDefinition module,
        TypeDefinition holder,
        CilInstructionCollection il,
        InjectedRuntime injected,
        byte[] keyMaterial,
        int variant,
        IReadOnlyList<string> names,
        SetDefinition? set = null,
        Reading? reading = null)
    {
        var run = reading ?? Reading.ForVariant(variant < 1 ? 1 : variant);
        var first = run.Resolves ? run.First : 0;
        var resolves = run.Resolves;

        List<MethodDefinition> built = [];
        var slots = variant < 1 ? 1 : variant;
        if (names.Count < slots)
            throw new ArgumentException(
                $"A variant of {slots} needs {slots} chosen names and was given {names.Count}.", nameof(names));
        var seed = Seed(keyMaterial);
        var returnAddress = RegisterLayout.FromSeed(seed).ReturnAddress;

        il.Add(CilOpCodes.Ldc_I4, slots);
        il.Add(CilOpCodes.Newarr, injected.ShapeRunDelegate!);
        for (var slot = 0; slot < slots; slot++)
        {
            // A shared prefix with an index would identify every shape at once.
            var shape = ShapeBuilder.Generate(module, holder, names[slot],
                seed, first + slot, returnAddress, injected.ShapeHostCall, set, resolves: resolves);
            ShapeTransformer.Rearrange(shape.CilMethodBody!, seed ^ (ulong)(first + slot));

            // A shape is entered once and loops for the whole run. Tiered compilation would only replace its body part
            // way through the loop.
            shape.ImplAttributes |= MethodImplAttributes.AggressiveOptimization;

            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, slot);
            il.Add(CilOpCodes.Ldnull);
            il.Add(CilOpCodes.Ldftn, shape);
            il.Add(CilOpCodes.Newobj, injected.ShapeRunConstructor!);
            il.Add(CilOpCodes.Stelem_Ref);
            built.Add(shape);
        }

        return built;
    }

    private static ulong Seed(byte[] keyMaterial)
    {
        return keyMaterial.Length == 0 ? 0UL : SeedRecovery.DiversificationSeed(keyMaterial);
    }
}
