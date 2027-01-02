using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Names the entry through which an emitted reader reads the value naming the object of a fault in flight.
/// </summary>
internal static class FaultInFlight
{
    public const string Named = "fault-in-flight";

    public static ApiMethod Shaped { get; } =
        new(Named, true, WordMasks.Word, [MeaningType.Reference, WordMasks.Word, WordMasks.Word]);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    public static MethodDefinition SupplyTo(
        IlTarget target, HostHandles handles, IReadOnlyList<(long Carrier, string Thrown)> made)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object, corlib.Int64, corlib.Int64]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        var il = body.Instructions;
        var nothing = new CilInstructionLabel();
        var interns = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brtrue, interns);

        foreach (var (carrier, thrown) in made)
        {
            var past = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I8, carrier);
            il.Add(CilOpCodes.Ldarg_2);
            il.Add(CilOpCodes.Xor);
            il.Add(CilOpCodes.Bne_Un, past);
            il.Add(CilOpCodes.Newobj, HostFaults.ConstructorOf(module, thrown));
            il.Add(CilOpCodes.Call, handles.Interns);
            il.Add(CilOpCodes.Ret);
            past.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Br, nothing);

        interns.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, handles.Interns);
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }
}
