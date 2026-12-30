using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives a body a region and places its handler in front of the try it protects.</summary>
internal static class BodyRegionWrap
{
    internal static bool Wrap(MethodDefinition method)
    {
        var body = method.CilMethodBody;
        if (body is null || body.ExceptionHandlers.Count > 0) return false;

        // The CLR does not allow a jmp or a tail call inside a region.
        var il = body.Instructions;
        if (il.Count == 0 || il.Any(instruction => instruction.OpCode.Code is CilCode.Jmp or CilCode.Tailcall))
            return false;

        var returnsValue = !method.Signature!.ReturnType.IsVoid();
        var held = returnsValue ? new CilLocalVariable(method.Signature.ReturnType) : null;
        if (held is not null) body.Declare(held);

        var pad = held is null
            ? new CilInstruction(CilOpCodes.Ret)
            : new CilInstruction(CilOpCodes.Ldloc, held);

        Leaves(il, held, pad);

        var handler = new CilInstruction(CilOpCodes.Endfinally);
        var start = il[0];
        il.Add(handler);
        il.Add(pad);
        if (held is not null) il.Add(new CilInstruction(CilOpCodes.Ret));

        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Fault,
            TryStart = new CilInstructionLabel(start),
            TryEnd = new CilInstructionLabel(handler),
            HandlerStart = new CilInstructionLabel(handler),
            HandlerEnd = new CilInstructionLabel(pad)
        });

        body.SortExceptionHandlers();
        RuntimeHandlerLayout.Place(body);
        il.CalculateOffsets();
        il.OptimizeMacros();

        return true;
    }

    internal static int Wrap(IEnumerable<MethodDefinition> methods)
    {
        var laid = 0;
        foreach (var method in methods)
            if (Wrap(method))
                laid++;

        return laid;
    }

    private static void Leaves(CilInstructionCollection il, CilLocalVariable? held, CilInstruction pad)
    {
        for (var at = 0; at < il.Count; at++)
        {
            if (il[at].OpCode != CilOpCodes.Ret) continue;

            if (held is null)
            {
                il[at].OpCode = CilOpCodes.Leave;
                il[at].Operand = new CilInstructionLabel(pad);

                continue;
            }

            il[at].OpCode = CilOpCodes.Stloc;
            il[at].Operand = held;
            il.Insert(++at, new CilInstruction(CilOpCodes.Leave, new CilInstructionLabel(pad)));
        }
    }
}
