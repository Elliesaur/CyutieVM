using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ParserTricks.Members;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Moves the code of a method into a handler that always runs. A reader that misses the handler only shows the code
///     in front of it.
/// </summary>
internal static class GuardedBody
{
    public static bool CanWrap(MethodDefinition method)
    {
        return !method.IsConstructor
               && method.Signature!.ReturnType is not (ByReferenceTypeSignature or PointerTypeSignature
                   or FunctionPointerTypeSignature)
               && method.CilMethodBody!.Instructions.All(one => one.OpCode.Code is not (CilCode.Tailcall or CilCode.Jmp
                   or CilCode.Localloc or CilCode.Arglist));
    }

    public static void Wrap(MethodDefinition method, Random draw)
    {
        var body = method.CilMethodBody!;
        var code = body.Instructions;
        code.ExpandMacros();
        code.CalculateOffsets();

        var returns = method.Signature!.ReturnType;
        var result = returns.ElementType is ElementType.Void ? null : new CilLocalVariable(returns);
        var ends = new CilInstruction(CilOpCodes.Endfinally);
        foreach (var handler in body.ExceptionHandlers)
            if (CilFlow.IndexOf(code, handler.HandlerEnd!) < 0)
                handler.HandlerEnd = ends.CreateLabel();

        if (result is not null) body.LocalVariables.Add(result);
        LeaveThrough(code, result, ends);
        var first = code[0];
        var after = result is null ? new CilInstruction(CilOpCodes.Ret) : new CilInstruction(CilOpCodes.Ldloc, result);
        var guarded = new CilInstruction(CilOpCodes.Leave, after.CreateLabel());
        code.InsertRange(0, [.. WriteDecoy(method, result, draw), guarded]);
        code.AddRange([ends, after]);
        if (result is not null) code.Add(CilOpCodes.Ret);

        // The clause of an outer region follows those of the regions inside it.
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Finally,
            TryStart = guarded.CreateLabel(),
            TryEnd = first.CreateLabel(),
            HandlerStart = first.CreateLabel(),
            HandlerEnd = after.CreateLabel()
        });
        code.OptimizeMacros();
    }

    private static void LeaveThrough(CilInstructionCollection code, CilLocalVariable? result, CilInstruction ends)
    {
        for (var at = code.Count - 1; at >= 0; at--)
        {
            if (code[at].OpCode.Code is not CilCode.Ret) continue;

            // The instruction is replaced in place to keep the jumps to it.
            if (result is null)
            {
                code[at].ReplaceWith(CilOpCodes.Br, ends.CreateLabel());

                continue;
            }

            code[at].ReplaceWith(CilOpCodes.Stloc, result);
            code.Insert(at + 1, new CilInstruction(CilOpCodes.Br, ends.CreateLabel()));
        }
    }

    private static IEnumerable<CilInstruction> WriteDecoy(
        MethodDefinition method, CilLocalVariable? result, Random draw)
    {
        var decoy = DecoyBodies.Create(method, draw);
        var locals = decoy.LocalVariables.ToArray();
        decoy.LocalVariables.Clear();
        foreach (var local in locals) method.CilMethodBody!.LocalVariables.Add(local);
        method.CilMethodBody!.InitializeLocals |= decoy.InitializeLocals;

        var code = decoy.Instructions.Take(decoy.Instructions.Count - 1);

        return result is null ? code : code.Append(new CilInstruction(CilOpCodes.Stloc, result));
    }
}
