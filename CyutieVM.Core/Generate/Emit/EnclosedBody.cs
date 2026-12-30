using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Wraps a finished body between a prologue and a run that executes however the body is left.</summary>
internal static class EnclosedBody
{
    public static void Enclose(
        MethodDefinition method, IReadOnlyList<CilInstruction> prologue, IReadOnlyList<CilInstruction> finishing)
    {
        Enclose(method, prologue, [], finishing);
    }

    /// <summary>Encloses a body and adds a run that only a fault leaving it passes through.</summary>
    public static void Enclose(
        MethodDefinition method,
        IReadOnlyList<CilInstruction> prologue,
        IReadOnlyList<CilInstruction> faulting,
        IReadOnlyList<CilInstruction> finishing)
    {
        foreach (var instruction in finishing)
            if (instruction.IsBranch())
                throw new EmissionException(
                    $"'{method.Name}' is finished by a run that branches and that run is written twice.");

        var body = method.CilMethodBody
                   ?? throw new EmissionException($"'{method.Name}' has no body and nothing is enclosed.");

        var code = body.Instructions;
        if (code.Count == 0) throw new EmissionException($"'{method.Name}' contains an empty body.");

        var resultType = GetReturnType(method);
        CilLocalVariable? kept = null;
        if (resultType is not null)
        {
            kept = new CilLocalVariable(resultType);
            body.LocalVariables.Add(kept);
        }

        var returns = new CilInstruction(resultType is null ? CilOpCodes.Ret : CilOpCodes.Ldloc, kept);
        var landing = finishing.Count > 0 ? finishing[0] : returns;
        var opens = code[0];

        List<CilInstruction> rewritten = [.. prologue];
        foreach (var instruction in code)
        {
            if (instruction.OpCode.Code is not CilCode.Ret)
            {
                rewritten.Add(instruction);

                continue;
            }

            if (kept is null)
            {
                instruction.OpCode = CilOpCodes.Leave;
                instruction.Operand = new CilInstructionLabel(landing);
                rewritten.Add(instruction);

                continue;
            }

            instruction.OpCode = CilOpCodes.Stloc;
            instruction.Operand = kept;
            rewritten.Add(instruction);
            rewritten.Add(new CilInstruction(CilOpCodes.Leave, new CilInstructionLabel(landing)));
        }

        List<CilInstruction> handler = [.. faulting, .. finishing.Select(Copied), new(CilOpCodes.Endfinally)];
        rewritten.AddRange(handler);
        rewritten.AddRange(finishing);
        rewritten.Add(returns);
        if (kept is not null) rewritten.Add(new CilInstruction(CilOpCodes.Ret));

        code.Clear();
        foreach (var instruction in rewritten) code.Add(instruction);

        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Fault,
            TryStart = new CilInstructionLabel(opens),
            TryEnd = new CilInstructionLabel(handler[0]),
            HandlerStart = new CilInstructionLabel(handler[0]),
            HandlerEnd = new CilInstructionLabel(landing)
        });

        body.SortExceptionHandlers();
        body.SizeBranches();
    }

    private static CilInstruction Copied(CilInstruction instruction)
    {
        return new CilInstruction(instruction.OpCode, instruction.Operand);
    }

    public static TypeSignature? GetReturnType(MethodDefinition method)
    {
        return method.Signature?.ReturnType is { } returned && returned.ElementType is not ElementType.Void
            ? returned
            : null;
    }
}
