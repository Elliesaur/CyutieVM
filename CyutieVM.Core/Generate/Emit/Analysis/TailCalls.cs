using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>
/// Marks every call from one engine body into another as a tail call when the caller returns immediately.
/// </summary>
internal static class TailCalls
{
    /// <summary>Returns the valid targets of a tail call in the declared types.</summary>
    public static IReadOnlySet<MethodDefinition> Engine(IReadOnlyList<TypeDefinition> declared)
    {
        HashSet<MethodDefinition> engine = new(ReferenceEqualityComparer.Instance);
        foreach (var method in declared.SelectMany(type => type.Methods)) engine.Add(method);

        return engine;
    }

    /// <summary>
    ///     Returns whether a body with no protected region calls an engine routine and returns immediately.
    /// </summary>
    public static bool Chains(MethodDefinition method, IReadOnlySet<MethodDefinition> engine)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return false;

        var code = body.Instructions;
        for (var at = 0; at + 1 < code.Count; at++)
            if (Returned(code, at, engine))
                return true;

        return false;
    }

    public static void Lay(IReadOnlyList<TypeDefinition> declared)
    {
        var engine = Engine(declared);

        foreach (var method in engine)
            if (method.CilMethodBody is { } body)
                Lay(body, engine);
    }

    private static void Lay(CilMethodBody body, IReadOnlySet<MethodDefinition> engine)
    {
        var code = body.Instructions;
        code.CalculateOffsets();

        List<int> calls = [];
        for (var at = 0; at + 1 < code.Count; at++)
        {
            if (!Returned(code, at, engine)) continue;
            if (Protected(body, code[at].Offset)) continue;

            calls.Add(at);
        }

        if (calls.Count == 0) return;

        // The call instruction becomes the prefix and a new call follows it. Branches and region bounds that referred
        // to the call then cover the prefix too. Iterating from last to first keeps the earlier positions valid.
        for (var index = calls.Count - 1; index >= 0; index--)
        {
            var call = code[calls[index]];
            code.Insert(calls[index] + 1, new CilInstruction(CilOpCodes.Call, call.Operand));
            call.ReplaceWith(CilOpCodes.Tailcall);
        }

        code.CalculateOffsets();
        code.OptimizeMacros();
    }

    private static bool Returned(CilInstructionCollection code, int at, IReadOnlySet<MethodDefinition> engine)
    {
        var call = code[at];
        if (call.OpCode.Code is not CilCode.Call) return false;
        if (call.Operand is not MethodDefinition callee || !engine.Contains(callee)) return false;
        if (code[at + 1].OpCode.Code is not CilCode.Ret) return false;

        return at == 0 || code[at - 1].OpCode.Code is not CilCode.Tailcall;
    }

    private static bool Protected(CilMethodBody body, int offset)
    {
        foreach (var handler in body.ExceptionHandlers)
        {
            if (Within(offset, handler.TryStart, handler.TryEnd)) return true;
            if (Within(offset, handler.HandlerStart, handler.HandlerEnd)) return true;
            if (handler.FilterStart is { } filter && Within(offset, filter, handler.HandlerStart)) return true;
        }

        return false;
    }

    private static bool Within(int offset, ICilLabel? from, ICilLabel? until)
    {
        return from is not null && offset >= from.Offset && (until is null || offset < until.Offset);
    }
}
