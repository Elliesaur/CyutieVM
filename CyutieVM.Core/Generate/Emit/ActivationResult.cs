using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>The entry through which a resumed activation's value leaves the engine as a host object.</summary>
internal static class ActivationResult
{
    public const string Named = "activation-answered-as";

    public static ApiMethod Shaped { get; } =
        new(Named, true, MeaningType.Reference, [WordMasks.Word]);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    /// <summary>Writes the host member that holds one value and returns it.</summary>
    public static MethodDefinition SupplyTo(IlTarget target)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Object, [corlib.UInt64]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Box, corlib.UInt64.Type);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }
}
