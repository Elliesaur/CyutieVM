using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Injection.Opening;

/// <summary>Reads the runs of assignments a body opens with that may be written in any order.</summary>
internal static class OpeningRegions
{
    internal static IReadOnlyList<IReadOnlyList<OpeningStatement>> Read(
        CilMethodBody body, MovableCalls movable)
    {
        List<IReadOnlyList<OpeningStatement>> regions = [];
        List<OpeningStatement> region = [];

        foreach (var statement in Statements(body, movable))
        {
            if (statement is null || !region.TrueForAll(statement.IsIndependentOf))
            {
                if (region.Count > 1) regions.Add([.. region]);
                region.Clear();
            }

            if (statement is not null) region.Add(statement);
        }

        if (region.Count > 1) regions.Add([.. region]);

        return regions;
    }

    private static IEnumerable<OpeningStatement?> Statements(CilMethodBody body, MovableCalls movable)
    {
        var instructions = body.Instructions;
        instructions.CalculateOffsets();

        var stops = Stops(body);
        var start = 0;
        var net = 0;

        for (var at = 0; at < instructions.Count; at++)
        {
            var instruction = instructions[at];
            if (at > start && stops.Contains(instruction.Offset)) yield break;
            if (!CilFlow.IsPlain(instruction)) yield break;

            // A statement ends where the stack is empty again. The opening has no branches and the net stack effect can
            // be summed.
            net += instruction.GetStackPushCount() - instruction.GetStackPopCount(body);
            if (net < 0) yield break;
            if (net != 0) continue;

            yield return Classify(body, movable, start, at + 1);
            start = at + 1;
        }
    }

    private static OpeningStatement? Classify(
        CilMethodBody body, MovableCalls movable, int start, int end)
    {
        var instructions = body.Instructions;
        var last = instructions[end - 1];
        if (!last.IsStloc() && last.OpCode.Code != CilCode.Stfld) return null;

        HashSet<int> localsRead = [];
        var readsState = false;
        var receivers = 0;

        for (var at = start; at < end - 1; at++)
        {
            var instruction = instructions[at];
            var code = instruction.OpCode.Code;

            // A statement records one target. A run with a second store spills a call's arguments and is rejected
            // because recording only the last write would hide the others.
            if (instruction.IsStloc() || instruction.IsStarg()) return null;
            if (MovableCalls.Refuses(code)) return null;
            if (MovableCalls.Observes(code)) readsState = true;
            if (instruction.IsLdarg() && instruction.GetParameterIndex() == 0) receivers++;

            if (instruction.IsLdloc()) localsRead.Add(instruction.GetLocalVariableIndex());

            if (code is not (CilCode.Call or CilCode.Callvirt)) continue;

            switch (movable.Classify(instruction.Operand as IMethodDescriptor))
            {
                case CallEffect.Refused:
                    return null;
                case CallEffect.Reads:
                    readsState = true;
                    break;
            }
        }

        if (last.IsStloc())
            return new OpeningStatement(start, end, last.GetLocalVariableIndex(), null, localsRead, readsState);

        // A field write is claimed only when this is pushed first as the only receiver and the run reads no state.
        var first = instructions[start];
        if (readsState || receivers != 1 || !first.IsLdarg() || first.GetParameterIndex() != 0)
            return null;
        if (body.Owner?.Signature is not { HasThis: true }) return null;

        // Fields are identified by name. Explicit layout lets two fields share an offset and is rejected.
        if (last.Operand is not FieldDefinition written) return null;
        if (written.DeclaringType is not { IsExplicitLayout: false }) return null;

        return new OpeningStatement(start, end, null, written.FullName, localsRead, false);
    }

    private static IReadOnlySet<int> Stops(CilMethodBody body)
    {
        var stops = CilFlow.TargetSet(body.Instructions);

        foreach (var handler in body.ExceptionHandlers)
        foreach (var boundary in new[]
                 {
                     handler.TryStart, handler.TryEnd, handler.HandlerStart,
                     handler.HandlerEnd, handler.FilterStart
                 })
            if (boundary is not null)
                stops.Add(boundary.Offset);

        return stops;
    }
}
