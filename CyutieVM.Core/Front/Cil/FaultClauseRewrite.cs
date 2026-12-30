using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites every fault clause as a finally that runs only where its region is left by an unwind.</summary>
internal sealed class FaultClauseRewrite : IInputRewrite
{
    /// <summary>
    ///     Determines whether the build's engine leaves a handler as the host does. Running a fault as a finally needs
    ///     that.
    /// </summary>
    public bool IsEnabled(RewriteContext context)
    {
        return TargetEngine.MatchesHostHandlerExit(context.Options);
    }

    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body
                && body.ExceptionHandlers.Any(handler => handler.HandlerType == CilExceptionHandlerType.Fault))
                Rewrite(module, body);
    }

    private static void Rewrite(ModuleDefinition module, CilMethodBody body)
    {
        var il = body.Instructions;
        il.ExpandMacros();

        foreach (var handler in body.ExceptionHandlers.Where(one => one.HandlerType == CilExceptionHandlerType.Fault))
        {
            if (handler is not
                {
                    TryStart: CilInstructionLabel { Instruction: { } entered },
                    TryEnd: CilInstructionLabel { Instruction: { } past },
                    HandlerStart: CilInstructionLabel { Instruction: { } first },
                    HandlerEnd: CilInstructionLabel { Instruction: { } after }
                })
                continue;

            var left = new CilLocalVariable(module.CorLibTypeFactory.Boolean);
            body.LocalVariables.Add(left);

            var from = il.IndexOf(entered);
            var to = il.IndexOf(past);
            HashSet<CilInstruction> inside = new(il.Skip(from).Take(to - from), ReferenceEqualityComparer.Instance);
            List<CilInstruction> exits =
            [
                .. inside.Where(one => one.OpCode.Code is CilCode.Leave
                                       && one.Operand is CilInstructionLabel { Instruction: { } target }
                                       && !inside.Contains(target))
            ];

            foreach (var exit in exits) Headed(il, exit, CilOpCodes.Ldc_I4_1, new CilInstruction(CilOpCodes.Stloc, left));

            Headed(il, entered, CilOpCodes.Ldc_I4_0, new CilInstruction(CilOpCodes.Stloc, left));

            var ends = new CilInstruction(CilOpCodes.Endfinally);
            il.Insert(il.IndexOf(after), ends);
            Headed(il, first, CilOpCodes.Ldloc, new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(ends)), left);

            handler.HandlerType = CilExceptionHandlerType.Finally;
        }

        il.CalculateOffsets();
    }

    private static void Headed(
        CilInstructionCollection il, CilInstruction head, CilOpCode code, CilInstruction next, object? operand = null)
    {
        var moved = new CilInstruction(head.OpCode, head.Operand);
        var at = il.IndexOf(head);
        head.OpCode = code;
        head.Operand = operand;
        il.Insert(at + 1, next);
        il.Insert(at + 2, moved);
    }
}
