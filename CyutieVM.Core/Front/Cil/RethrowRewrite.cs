using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites a rethrow inside a handler as a throw of the object the handler caught.</summary>
internal sealed class RethrowRewrite : IInputRewrite
{
    public bool IsEnabled(RewriteContext context)
    {
        return TargetEngine.MatchesHostHandlerExit(context.Options);
    }

    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && body.Instructions.Any(one => one.OpCode.Code == CilCode.Rethrow))
                Rewrite(module, body);
    }

    private static void Rewrite(ModuleDefinition module, CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        instructions.CalculateOffsets();

        List<(CilInstruction Rethrow, CilExceptionHandler Receiver)> raised = [];
        foreach (var instruction in instructions)
            if (instruction.OpCode.Code == CilCode.Rethrow && Innermost(body, instruction) is { } receiver)
                raised.Add((instruction, receiver));

        Dictionary<CilExceptionHandler, CilLocalVariable> kept = [];
        foreach (var (rethrow, receiver) in raised)
        {
            if (!kept.TryGetValue(receiver, out var caught))
            {
                if (CaughtLocal(module, body, receiver) is not { } local) continue;

                caught = local;
                kept[receiver] = caught;
            }

            rethrow.OpCode = CilOpCodes.Ldloc;
            rethrow.Operand = caught;
            instructions.Insert(instructions.IndexOf(rethrow) + 1, new CilInstruction(CilOpCodes.Throw));
        }

        instructions.OptimizeMacros();
    }

    private static CilLocalVariable? CaughtLocal(ModuleDefinition module, CilMethodBody body, CilExceptionHandler receiver)
    {
        if (receiver.HandlerStart is not CilInstructionLabel { Instruction: { } first }) return null;

        if (first.IsStloc()) return first.GetLocalVariable(body.LocalVariables);
        if (first.OpCode.Code != CilCode.Pop) return null;

        TypeSignature taken = receiver.ExceptionType?.ToTypeSignature(false) ?? module.CorLibTypeFactory.Object;
        var local = body.Declare(new CilLocalVariable(taken));
        first.OpCode = CilOpCodes.Stloc;
        first.Operand = local;

        return local;
    }

    private static CilExceptionHandler? Innermost(CilMethodBody body, CilInstruction instruction)
    {
        CilExceptionHandler? innermost = null;
        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.HandlerType is not (CilExceptionHandlerType.Exception or CilExceptionHandlerType.Filter))
                continue;
            if (handler.HandlerStart?.Offset is not { } from || handler.HandlerEnd?.Offset is not { } to) continue;
            if (instruction.Offset < from || instruction.Offset >= to) continue;

            if (innermost?.HandlerStart?.Offset is { } closest && closest > from) continue;

            innermost = handler;
        }

        return innermost;
    }
}
