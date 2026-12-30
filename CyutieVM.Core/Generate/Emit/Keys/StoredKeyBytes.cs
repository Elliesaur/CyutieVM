using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names the entry through which an emitted reader reaches the material it recovers a seed from.</summary>
internal static class StoredKeyBytes
{
    public const string Named = "seed-material";

    public static ApiMethod Shaped { get; } = new(Named, true, MeaningType.Reference, []);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    /// <summary>Writes and supplies the callee that returns one run of material.</summary>
    public static MethodDefinition SupplyTo(
        IlTarget target, IReadOnlyList<byte> material, BoundKeyBytes? bound,
        FieldDefinition? watermark = null, int published = 0)
    {
        if (material.Count == 0)
            throw new EmissionException("A seed is recovered from material but this build has none.");

        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var bytes = module.CorLibTypeFactory.Byte;
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(bytes.MakeSzArrayType()));

        target.Holder.Methods.Add(side);

        var carried = bound is null ? material : bound.Masking(material);
        var body = new CilMethodBody();
        side.CilMethodBody = body;

        var il = body.Instructions;
        Assemble(il, bytes, carried, module, material, watermark, published, body);
        if (bound is not null)
        {
            bound.WriteMask(il);
            il.Add(CilOpCodes.Call, bound.Recovers);
        }

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }

    private static void Assemble(
        CilInstructionCollection il, CorLibTypeSignature bytes, IReadOnlyList<byte> carried,
        ModuleDefinition module, IReadOnlyList<byte> material, FieldDefinition? watermark, int published,
        CilMethodBody body)
    {
        var marked = Marked(module, il, body, watermark, published);

        il.Add(CilOpCodes.Ldc_I4, carried.Count);
        il.Add(CilOpCodes.Newarr, bytes.ToTypeDefOrRef());
        for (var at = 0; at < carried.Count; at++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, at);
            if (marked is not null && at < published) Watermarked(il, marked, at, carried[at] ^ material[at]);
            else il.Add(CilOpCodes.Ldc_I4, (int)carried[at]);

            il.Add(CilOpCodes.Stelem_I1);
        }
    }

    private static void Watermarked(CilInstructionCollection il, CilLocalVariable marked, int at, int masking)
    {
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldc_I4, at);
        il.Add(CilOpCodes.Ldelem_U1);
        if (masking == 0) return;

        il.Add(CilOpCodes.Ldc_I4, masking);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Conv_U1);
    }

    private static CilLocalVariable? Marked(
        ModuleDefinition module, CilInstructionCollection il, CilMethodBody body,
        FieldDefinition? watermark, int published)
    {
        if (watermark is null || published <= 0) return null;

        var local = new CilLocalVariable(module.CorLibTypeFactory.Byte.MakeSzArrayType());
        body.LocalVariables.Add(local);

        il.Add(CilOpCodes.Ldc_I4, published);
        il.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Byte.Type);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Ldtoken, watermark);
        il.Add(CilOpCodes.Call, module.DefaultImporter.ImportMethod(
            typeof(System.Runtime.CompilerServices.RuntimeHelpers).GetMethod(
                nameof(System.Runtime.CompilerServices.RuntimeHelpers.InitializeArray),
                [typeof(Array), typeof(RuntimeFieldHandle)])!));
        il.Add(CilOpCodes.Stloc, local);

        return local;
    }
}
