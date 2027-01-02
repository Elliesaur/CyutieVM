using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Names the entry that gives the carrier of a fault whose object the host holds.</summary>
internal static class FaultCarrier
{
    public const string Named = "fault-carrier";

    public static ApiMethod Shaped { get; } = new(Named, true, WordMasks.Word, [MeaningType.Reference, WordMasks.Word]);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    /// <summary>
    ///     Writes the callee that returns the carrier of one fault's object under a code and supplies it. The types
    ///     that derive from others come first.
    /// </summary>
    public static MethodDefinition SupplyTo(
        IlTarget target, IReadOnlyList<(long Carrier, string Thrown)> named, long rooted)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object, corlib.Int64]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        var il = body.Instructions;

        foreach (var (carrier, thrown) in named)
        {
            if (Reached(module, thrown) is not { } type) continue;

            var past = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Isinst, type);
            il.Add(CilOpCodes.Brfalse, past);
            il.Add(CilOpCodes.Ldc_I8, carrier);
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Xor);
            il.Add(CilOpCodes.Ret);
            past.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldc_I8, rooted);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }

    private static ITypeDefOrRef? Reached(ModuleDefinition module, string thrown)
    {
        foreach (var declared in module.GetAllTypes())
            if (string.Equals(declared.FullName, thrown, StringComparison.Ordinal))
                return declared;

        foreach (var referred in module.GetImportedTypeReferences())
            if (string.Equals(referred.FullName, thrown, StringComparison.Ordinal))
                return referred;

        return HostFaults.TypeOf(module, thrown);
    }
}
