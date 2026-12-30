using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Removes the check and the throw of each argument guard in the injected copy.</summary>
internal sealed class RuntimeGuardStripper : IProtectionStage
{
    public int RemovedCount { get; private set; }

    public string Name => "guard stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        RemovedCount = Strip(injected);
        return injected;
    }

    public static int Strip(IReadOnlyList<TypeDefinition> injected)
    {
        var removed = 0;
        foreach (var type in injected.SelfAndNested())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                removed += StripBody(body);

        return removed;
    }

    private static int StripBody(CilMethodBody body)
    {
        body.Instructions.CalculateOffsets();

        var removed = 0;
        var stack = StackProducers.For(body);
        for (var i = body.Instructions.Count - 1; i >= 0; i--)
        {
            if (body.Instructions[i].OpCode.Code != CilCode.Throw) continue;
            if (GuardRangeEndingAt(stack, i) is not var (first, last)) continue;

            for (var at = last; at >= first; at--)
                body.Instructions.RemoveAt(at);
            body.Instructions.CalculateOffsets();
            removed++;
            i = first;
        }

        return removed;
    }

    private static (int First, int Last)? GuardRangeEndingAt(StackProducers stack, int throwIndex)
    {
        var body = stack.Body;
        var instructions = body.Instructions;

        if (RunStart(stack, throwIndex) is not { } constructionStart) return null;
        if (!ConstructsException(instructions, constructionStart, throwIndex - 1)) return null;

        var branchIndex = constructionStart - 1;
        if (branchIndex < 0 || throwIndex + 1 >= instructions.Count) return null;
        var after = instructions[throwIndex + 1].Offset;

        // A ternary throw tests a duplicate of the value it is about to assign. The throw path starts with pops that
        // discard it. They belong to the guard and are skipped to find the branch.
        while (branchIndex > 0 && instructions[branchIndex].OpCode.Code == CilCode.Pop)
            branchIndex--;

        if (!IsConditionalBranchTo(instructions[branchIndex], after)) return null;

        // The condition the branch consumes must decide and do nothing else.
        if (RunStart(stack, branchIndex) is not { } conditionStart) return null;

        // A compound condition such as `if (i < 0 || i > n) throw` has several branches. Earlier ones jump the other
        // way. Every branch to the throw or past it belongs to the guard.
        var first = conditionStart;
        var reachedByThrow = instructions[constructionStart].Offset;
        while (first > 0 && IsConditionalBranchTo(instructions[first - 1], after, reachedByThrow))
        {
            if (RunStart(stack, first - 1) is not { } earlier) break;

            first = earlier;
        }

        for (var i = first; i < branchIndex; i++)
            if (!IsPureDecision(instructions[i]) && !IsConditionalBranchTo(instructions[i], after, reachedByThrow))
                return null;

        conditionStart = first;

        // The cut is safe when the stack is the same at the guard's entry and at its branch. Measuring to the throw
        // would wrongly refuse a ternary throw.
        return stack.Net(instructions[conditionStart], instructions[branchIndex]) == 0
               && IsSeverable(body, conditionStart, throwIndex)
            ? (conditionStart, throwIndex)
            : null;
    }

    private static bool IsConditionalBranchTo(CilInstruction instruction, int over, int? into = null)
    {
        if (!instruction.IsConditionalBranch()) return false;

        return instruction.Operand is ICilLabel target
               && (target.Offset == over || (into is { } start && target.Offset == start));
    }

    private static int? RunStart(StackProducers stack, int consumerIndex)
    {
        var instructions = stack.Body.Instructions;
        var consumer = instructions[consumerIndex];
        if (stack.Pops(consumer) is not { } wanted || stack.Start(consumer, wanted) is not { } start) return null;

        var first = instructions.IndexOf(start);
        if (consumerIndex - first > StraightLineWindow.Instructions) return null;

        for (var i = first; i < consumerIndex; i++)
            if (!CilFlow.IsPlain(instructions[i]))
                return null;

        return first;
    }

    private static bool ConstructsException(IList<CilInstruction> instructions, int first, int last)
    {
        for (var i = first; i <= last; i++)
            if (instructions[i].OpCode.Code == CilCode.Newobj
                && instructions[i].Operand is IMethodDescriptor { DeclaringType.Name: { } name }
                && name.EndsWith("Exception", StringComparison.Ordinal))
                return true;

        return false;
    }

    private static bool IsPureDecision(CilInstruction instruction)
    {
        return instruction.OpCode.Code
                   is CilCode.Nop or CilCode.Dup
                   or CilCode.Ldnull or CilCode.Ldlen
                   or CilCode.Ceq or CilCode.Cgt or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un
                   or CilCode.Add or CilCode.Sub or CilCode.And or CilCode.Or or CilCode.Xor
                   or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un or CilCode.Neg or CilCode.Not
                   or CilCode.Isinst
               || instruction.IsLdarg() || instruction.IsLdloc() || instruction.IsLdcI4()
               || instruction.OpCode.Code
                   is CilCode.Ldarga or CilCode.Ldarga_S or CilCode.Ldloca or CilCode.Ldloca_S
                   or CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8
               || instruction.OpCode.Code.ToString().StartsWith("Ldfld", StringComparison.Ordinal)
               || instruction.OpCode.Code.ToString().StartsWith("Ldsfld", StringComparison.Ordinal)
               || instruction.OpCode.Code.ToString().StartsWith("Conv_", StringComparison.Ordinal);
    }

    private static bool IsSeverable(CilMethodBody body, int first, int last)
    {
        var instructions = body.Instructions;
        var from = instructions[first].Offset;
        var to = instructions[last].Offset;

        bool Inside(int offset)
        {
            return offset >= from && offset <= to;
        }

        bool InsideLabel(ICilLabel? label)
        {
            return label is not null && Inside(label.Offset);
        }

        for (var i = 0; i < instructions.Count; i++)
        {
            if (i >= first && i <= last) continue;
            if (CilFlow.Targets(instructions[i]).Any(Inside)) return false;
        }

        foreach (var handler in body.ExceptionHandlers)
            if (InsideLabel(handler.TryStart) || InsideLabel(handler.TryEnd)
                                              || InsideLabel(handler.HandlerStart)
                                              || InsideLabel(handler.HandlerEnd)
                                              || InsideLabel(handler.FilterStart))
                return false;

        return true;
    }
}
