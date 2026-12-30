using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>
///     Answers the system checks in the kept types of an artifact that runs on one system and removes what another
///     system would run. An artifact that asked as it runs could be told the wrong one.
/// </summary>
internal static class SystemBranches
{
    public static void Settle(IReadOnlyList<TypeDefinition> types, bool isWindows)
    {
        foreach (var method in types.SelfAndNested().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body && Answer(body.Instructions, isWindows))
                RemoveUnreached(body);
    }

    private static bool Answer(CilInstructionCollection code, bool isWindows)
    {
        var isAnswered = false;
        code.ExpandMacros();
        for (var at = 0; at < code.Count; at++)
        {
            if (!Asks(code[at])) continue;

            isAnswered = true;
            var next = code[at + 1];
            if (next.OpCode.Code is not (CilCode.Brtrue or CilCode.Brfalse))
            {
                code[at].ReplaceWith(isWindows ? CilOpCodes.Ldc_I4_1 : CilOpCodes.Ldc_I4_0);
                continue;
            }

            code[at].ReplaceWithNop();
            if (next.OpCode.Code is CilCode.Brtrue == isWindows) next.ReplaceWith(CilOpCodes.Br, next.Operand!);
            else next.ReplaceWithNop();
        }

        code.OptimizeMacros();

        return isAnswered;
    }

    private static bool Asks(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Call
               && instruction.Operand is IMethodDescriptor called
               && called.Name?.ToString() == nameof(OperatingSystem.IsWindows)
               && called.DeclaringType?.FullName == typeof(OperatingSystem).FullName;
    }

    private static void RemoveUnreached(CilMethodBody body)
    {
        var code = body.Instructions;
        code.CalculateOffsets();
        var reached = Reach(body);
        foreach (var handler in body.ExceptionHandlers.ToArray())
        {
            if (!Range(code, handler.TryStart, handler.TryEnd).Any(at => reached[at]))
            {
                body.ExceptionHandlers.Remove(handler);
                continue;
            }

            handler.TryStart = Kept(code, reached, handler.TryStart);
            handler.TryEnd = Kept(code, reached, handler.TryEnd);
            handler.HandlerStart = Kept(code, reached, handler.HandlerStart);
            handler.HandlerEnd = Kept(code, reached, handler.HandlerEnd);
            handler.FilterStart = Kept(code, reached, handler.FilterStart);
        }

        for (var at = code.Count - 1; at >= 0; at--)
            if (!reached[at])
                code.RemoveAt(at);

        code.CalculateOffsets();
    }

    private static bool[] Reach(CilMethodBody body)
    {
        var code = body.Instructions;
        var reached = new bool[code.Count];
        Stack<int> pending = new([0]);
        while (pending.TryPop(out var at))
        {
            if (reached[at]) continue;

            reached[at] = true;
            if (GoesOn(code[at])) pending.Push(at + 1);

            if (code[at].Operand is ICilLabel target) pending.Push(IndexOf(code, target));
            if (code[at].Operand is IEnumerable<ICilLabel> targets)
                foreach (var one in targets)
                    pending.Push(IndexOf(code, one));

            foreach (var handler in body.ExceptionHandlers)
            {
                if (at < IndexOf(code, handler.TryStart!) || at >= IndexOf(code, handler.TryEnd!)) continue;

                pending.Push(IndexOf(code, handler.HandlerStart!));
                if (handler.FilterStart is { } filter) pending.Push(IndexOf(code, filter));
            }
        }

        return reached;
    }

    private static bool GoesOn(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl
            is not (CilFlowControl.Branch or CilFlowControl.Return or CilFlowControl.Throw);
    }

    // A region boundary moves to the first instruction kept at or after it.
    private static ICilLabel? Kept(CilInstructionCollection code, bool[] reached, ICilLabel? label)
    {
        if (label is null) return null;

        var at = IndexOf(code, label);
        while (at < code.Count && !reached[at]) at++;

        return at < code.Count ? new CilInstructionLabel(code[at]) : code.EndLabel;
    }

    private static IEnumerable<int> Range(CilInstructionCollection code, ICilLabel? start, ICilLabel? end)
    {
        for (var at = IndexOf(code, start!); at < IndexOf(code, end!); at++) yield return at;
    }

    // The end of the last region may lie behind the last instruction.
    private static int IndexOf(CilInstructionCollection code, ICilLabel label)
    {
        var at = code.GetIndexByOffset(label.Offset);

        return at < 0 ? code.Count : at;
    }
}
