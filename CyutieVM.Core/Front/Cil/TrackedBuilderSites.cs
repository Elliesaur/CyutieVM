using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Cil;

internal static class TrackedBuilderSites
{
    private const int MostValueInstructions = 64;

    public static IReadOnlySet<CilInstruction> Find(MethodDefinition? method)
    {
        if (method?.CilMethodBody is not { } body) return new HashSet<CilInstruction>();

        var targets = BranchTargets(body);
        var stack = LiftedBody.Of(body).Stack;
        var owned = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        var instructions = body.Instructions;

        for (var i = 0; i < instructions.Count; i++)
        {
            if (!IsBuilderConstruction(instructions[i])) continue;
            if (ReadsChainEnd(stack, targets, i, null, out _)) owned.Add(instructions[i]);
        }

        return owned;
    }

    public static bool AppendsWholeNumber(MethodDefinition? method)
    {
        if (method?.CilMethodBody is not { } body) return false;

        var targets = BranchTargets(body);
        var stack = LiftedBody.Of(body).Stack;
        var instructions = body.Instructions;

        for (var i = 0; i < instructions.Count; i++)
        {
            if (!IsBuilderConstruction(instructions[i])) continue;

            List<CilInstruction> appends = [];
            if (!ReadsChainEnd(stack, targets, i, appends, out _)) continue;

            foreach (var append in appends)
                if (append.Operand is IMethodDescriptor callee
                    && callee.Signature is { ParameterTypes.Count: 1 } signature
                    && BuilderLowering.WholeNumber(signature.ParameterTypes[0]) is not null)
                    return true;
        }

        return false;
    }

    private static bool ReadsChainEnd(
        StackProducers stack, IReadOnlySet<CilInstruction> targets, int start,
        List<CilInstruction>? appends, out string refusal)
    {
        refusal = "the chain runs off the end of the body without being read";
        var instructions = stack.Body.Instructions;
        var builder = instructions[start];
        var at = SkipNops(instructions, targets, start + 1);

        // A builder stays on the stack between its calls or in its own slot. The slot is claimed only where nothing
        // else uses it.
        CilLocalVariable? held = null;
        if (at >= 0 && at < instructions.Count && instructions[at].IsStloc()
            && instructions[at].Operand is CilLocalVariable slot)
        {
            held = slot;
            at = SkipNops(instructions, targets, at + 1);
        }

        while (at >= 0 && at < instructions.Count)
        {
            // A branch into the middle would make this run something other than the builder's whole life.
            if (targets.Contains(instructions[at]))
            {
                refusal = "something branches into the middle of the chain";
                return false;
            }

            if (held is not null)
            {
                if (!instructions[at].IsLdloc() || !ReferenceEquals(instructions[at].Operand, held))
                {
                    refusal = "the slot holding the builder is read by something outside the chain";
                    return false;
                }

                builder = instructions[at];
                at = SkipNops(instructions, targets, at + 1);
                if (at < 0 || at >= instructions.Count || targets.Contains(instructions[at]))
                {
                    refusal = "something branches into the middle of the chain";
                    return false;
                }
            }

            var pushed = at;
            var call = OurCall(stack, targets, at, held, builder, out refusal);
            if (call < 0) return false;

            if (IsBuilderCall(instructions[call], "ToString", 0))
            {
                if (held is null || NamedNowhereElse(instructions, held, start, call)) return true;

                refusal = "the slot holding the builder is named outside the chain";
                return false;
            }

            if (!IsBuilderCall(instructions[call], "Append", 1)
                || !Appendable(instructions, pushed, call))
            {
                refusal = Unwritable(instructions[call]);
                return false;
            }

            appends?.Add(instructions[call]);
            builder = instructions[call];

            at = SkipNops(instructions, targets, call + 1);
            if (at >= 0 && held is not null && at < instructions.Count
                && instructions[at].OpCode.Code == CilCode.Pop)
                at = SkipNops(instructions, targets, at + 1);
        }

        return false;
    }

    public static IReadOnlyList<string> Refusals(MethodDefinition? method)
    {
        if (method?.CilMethodBody is not { } body) return [];

        var targets = BranchTargets(body);
        var stack = LiftedBody.Of(body).Stack;
        var instructions = body.Instructions;
        List<string> refusals = [];

        for (var i = 0; i < instructions.Count; i++)
        {
            if (!IsBuilderConstruction(instructions[i])) continue;
            if (!ReadsChainEnd(stack, targets, i, null, out var refusal)) refusals.Add(refusal);
        }

        return refusals;
    }

    private static string Unwritable(CilInstruction append)
    {
        if (append.Operand is not IMethodDescriptor callee || callee.Signature is not { } signature)
            return "the builder is used in a way this compile does not read";

        if (signature.ParameterTypes.Count == 0)
            return $"the chain ends in {callee.Name} instead of a read of the builder's text";

        var appended = signature.ParameterTypes[0].FullName;
        if (callee.Name != "Append")
            return $"the chain reaches {callee.Name} that is not an append or a read";

        return appended == "System.String"
            ? "the builder is given a string whose characters this compile cannot address"
            : $"this compile cannot write the {appended} given to the builder";
    }

    private static int SkipNops(
        CilInstructionCollection instructions, IReadOnlySet<CilInstruction> targets, int from)
    {
        var at = from;
        while (at < instructions.Count && instructions[at].OpCode.Code == CilCode.Nop)
        {
            if (targets.Contains(instructions[at])) return -1;
            at++;
        }

        return at;
    }

    private static int OurCall(
        StackProducers stack, IReadOnlySet<CilInstruction> targets, int from, CilLocalVariable? held,
        CilInstruction builder, out string refusal)
    {
        var instructions = stack.Body.Instructions;
        refusal = "the builder is not taken by one call of its own that this reads";
        if (stack.Consumers(builder) is not [{ } use] || !IsOurs(use.Instruction, use.Depth)) return -1;

        var call = instructions.IndexOf(use.Instruction);
        if (call < from) return -1;

        refusal = "the run reaching a call on the builder is longer than this reads";
        if (call - from >= MostValueInstructions) return -1;

        for (var at = from; at <= call; at++)
        {
            var instruction = instructions[at];
            if (at > from && targets.Contains(instruction))
            {
                refusal = "the value being appended is reached two ways and needs control flow the chain cannot span";
                return -1;
            }

            if (!CilFlow.IsPlain(instruction))
            {
                refusal = "the value being appended needs control flow and a chain of one run of instructions cannot "
                          + "span it";
                return -1;
            }

            if (held is not null && ReferenceEquals(instruction.Operand, held))
            {
                refusal = "the slot holding the builder is read while an appended value is worked out";
                return -1;
            }
        }

        return call;
    }

    private static bool IsOurs(CilInstruction instruction, int depth)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) return false;
        if (instruction.Operand is not IMethodDescriptor callee) return false;
        if (!IsBuilderOrObject(callee.DeclaringType)) return false;
        if (callee.Signature is not { } signature) return false;

        return signature.ParameterTypes.Count == depth && depth <= 1;
    }

    private static bool Appendable(CilInstructionCollection instructions, int pushed, int append)
    {
        if (instructions[append].Operand is not IMethodDescriptor callee) return false;
        if (callee.Signature is not { ParameterTypes.Count: 1 } signature) return false;
        if (!signature.ParameterTypes[0].IsTypeOf("System", "String")) return true;

        return append - pushed == 1 && instructions[pushed].OpCode.Code == CilCode.Ldstr;
    }

    private static bool NamedNowhereElse(
        CilInstructionCollection instructions, CilLocalVariable held, int start, int end)
    {
        for (var i = 0; i < instructions.Count; i++)
            if ((i < start || i > end) && ReferenceEquals(instructions[i].Operand, held))
                return false;

        return true;
    }

    private static bool IsBuilderConstruction(CilInstruction instruction)
    {
        return instruction.OpCode.Code == CilCode.Newobj
               && instruction.Operand is IMethodDescriptor ctor
               && FrameworkTypes.IsStringBuilder(ctor.DeclaringType)
               && ctor.Signature is { } signature
               && (signature.ParameterTypes.Count == 0
                   || (signature.ParameterTypes.Count == 1
                       && signature.ParameterTypes[0].IsTypeOf("System", "Int32")));
    }

    private static bool IsBuilderOrObject(ITypeDescriptor? type)
    {
        return FrameworkTypes.IsStringBuilder(type) || type?.IsTypeOf("System", "Object") == true;
    }

    private static bool IsBuilderCall(CilInstruction instruction, string name, int parameters)
    {
        // csc emits a builder's ToString call against Object. The declaring type alone does not identify what is read.
        return instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt
               && instruction.Operand is IMethodDescriptor callee
               && IsBuilderOrObject(callee.DeclaringType)
               && callee.Name == name
               && callee.Signature is { } signature
               && signature.ParameterTypes.Count == parameters
               && (parameters == 0 || Writable(signature.ParameterTypes[0]));
    }

    private static bool Writable(ITypeDescriptor? type)
    {
        return CorLibScalars.ElementTypeOf(type) is ElementType.String or ElementType.Char or ElementType.Boolean
               || BuilderLowering.WholeNumber(type) is not null;
    }

    private static IReadOnlySet<CilInstruction> BranchTargets(CilMethodBody body)
    {
        var targets = new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance);

        foreach (var instruction in body.Instructions)
        foreach (var offset in CilFlow.Targets(instruction))
            if (body.Instructions.GetByOffset(offset) is { } target)
                targets.Add(target);

        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.HandlerStart is { } handlerStart
                && body.Instructions.GetByOffset(handlerStart.Offset) is { } entry) targets.Add(entry);
            if (handler.FilterStart is { } filterStart
                && body.Instructions.GetByOffset(filterStart.Offset) is { } filter) targets.Add(filter);
            if (handler.TryStart is { } tryStart
                && body.Instructions.GetByOffset(tryStart.Offset) is { } tried) targets.Add(tried);
        }

        return targets;
    }
}
