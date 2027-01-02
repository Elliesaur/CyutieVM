using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Names the entry that gives the host the object a stopped activation is resumed through.</summary>
internal static class FakeFrame
{
    public const string Named = "activation-stood-in";

    public static ApiMethod Shaped { get; } =
        new(Named, true, WordMasks.Word, [MeaningType.Reference]);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    public static MethodDefinition SupplyTo(IlTarget target, HostHandles handles)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Call, handles.Interns);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }
}
