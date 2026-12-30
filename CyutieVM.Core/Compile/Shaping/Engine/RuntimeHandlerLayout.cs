using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Places a protected region's handler before the try it protects.</summary>
internal sealed class RuntimeHandlerLayout : IProtectionStage
{
    public string Name => "handler layout";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Place(injected);
        return injected;
    }

    public static int Place(IReadOnlyList<TypeDefinition> injected)
    {
        var laid = 0;
        foreach (var type in injected.SelfAndNested())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                laid += Place(body);

        return laid;
    }

    public static int Place(CilMethodBody body)
    {
        if (body.ExceptionHandlers.Count == 0) return 0;

        body.Instructions.CalculateOffsets();

        var order = body.ExceptionHandlers
            .Where(handler => handler.TryStart is not null && IsAlone(body, handler))
            .OrderByDescending(handler => handler.TryStart!.Offset)
            .ToList();

        var laid = 0;
        foreach (var handler in order)
            if (Move(body.Instructions, handler))
                laid++;

        // A move changes branch distances. A short branch that cannot reach its target would fail the image build.
        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();

        return laid;
    }

    private static bool IsAlone(CilMethodBody body, CilExceptionHandler handler)
    {
        foreach (var other in body.ExceptionHandlers)
        {
            if (ReferenceEquals(other, handler)) continue;
            if (Span(other) is not { } theirs || Span(handler) is not { } ours) return false;
            if (ours.Starts < theirs.Ends && theirs.Starts < ours.Ends) return false;
        }

        return true;
    }

    private static (int Starts, int Ends)? Span(CilExceptionHandler handler)
    {
        if (handler.TryStart is not { } starts) return null;
        if (handler.TryEnd is not { } closes) return null;
        if (handler.HandlerStart is not { } opens) return null;
        if (handler.HandlerEnd is not { } ends) return null;

        var first = Math.Min(starts.Offset, (handler.FilterStart ?? opens).Offset);

        return (first, Math.Max(closes.Offset, ends.Offset));
    }

    private static bool Move(CilInstructionCollection instructions, CilExceptionHandler handler)
    {
        if (handler.TryStart is not { } tryStart) return false;
        if (handler.TryEnd is not { } tryEnd) return false;
        if (handler.HandlerStart is not { } handlerStart) return false;
        if (handler.HandlerEnd is not { } handlerEnd) return false;

        instructions.CalculateOffsets();
        var at = Offsets(instructions);

        // A filter opens the block and its handler follows without a gap. The two move together.
        var opens = handler.FilterStart ?? handlerStart;

        if (!at.TryGetValue(tryStart.Offset, out var into)) return false;
        if (!at.TryGetValue(opens.Offset, out var first)) return false;
        if (!at.TryGetValue(handlerEnd.Offset, out var last)) return false;
        if (!at.TryGetValue(tryEnd.Offset, out var ends)) return false;

        // Moving the block also moves the end of the try. A region with any other layout is left alone.
        if (ends != first || into >= first || last <= first) return false;

        var target = instructions[into];
        List<CilInstruction> block = [];
        for (var i = first; i < last; i++) block.Add(instructions[i]);
        for (var i = last - 1; i >= first; i--) instructions.RemoveAt(i);

        // Code that fell through into the try now branches over the block moved in front of it.
        instructions.Insert(into, new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(target)));
        for (var i = 0; i < block.Count; i++) instructions.Insert(into + 1 + i, block[i]);

        // The end of the try needs its own instruction. An enclosing region may move the following instruction and
        // leave a nested region that ends before it starts.
        var closes = new CilInstruction(CilOpCodes.Nop);
        instructions.Insert(into + 1 + block.Count + (first - into), closes);

        handler.TryEnd = new CilInstructionLabel(closes);
        handler.HandlerEnd = new CilInstructionLabel(target);

        return true;
    }

    private static Dictionary<int, int> Offsets(CilInstructionCollection instructions)
    {
        Dictionary<int, int> at = [];
        for (var i = 0; i < instructions.Count; i++) at[instructions[i].Offset] = i;

        return at;
    }
}
