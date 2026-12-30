using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Stores a boxed struct at once where the box would otherwise stay on the stack past a later store.</summary>
internal sealed class StackedBoxRewrite : SiteRewrite<CilInstruction>
{
    private static readonly CilInstructionPattern SlotLoad = new(null,
        CilCode.Ldloc, CilCode.Ldloc_S, CilCode.Ldloc_0, CilCode.Ldloc_1, CilCode.Ldloc_2, CilCode.Ldloc_3,
        CilCode.Ldarg, CilCode.Ldarg_S, CilCode.Ldarg_0, CilCode.Ldarg_1, CilCode.Ldarg_2, CilCode.Ldarg_3);

    private static readonly CilInstructionPattern StructBox = new(
        operand => operand is TypeDefinition { IsValueType: true, IsEnum: false }, CilCode.Box);

    private static readonly SequencePattern<CilInstruction> SlotBox =
        SlotLoad + StructBox + Pattern.Any<CilInstruction>();

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(StructBox.Matches);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        var instructions = body.Body.Instructions;

        return InstructionWindows.Matching(instructions, SlotBox)
            .Where(window => !window[2].IsStloc() && !window[2].IsStarg() && !IsTargeted(body.Body, window[2]))
            .Select(window => window[1]);
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction box)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        var held = body.Declare(new CilLocalVariable(context.Module.CorLibTypeFactory.Object));
        var at = instructions.IndexOf(box);
        instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Stloc, held));
        instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Ldloc, held));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.Instructions.OptimizeMacros();
    }

    internal static bool IsTargeted(CilMethodBody body, CilInstruction target)
    {
        foreach (var instruction in body.Instructions)
        foreach (var label in instruction.Labels())
            if (Names(label, target))
                return true;

        foreach (var handler in body.ExceptionHandlers)
            if (Names(handler.TryStart, target) || Names(handler.TryEnd, target)
                                                || Names(handler.HandlerStart, target)
                                                || Names(handler.HandlerEnd, target)
                                                || Names(handler.FilterStart, target))
                return true;

        return false;
    }

    internal static HashSet<CilInstruction> TargetsOf(CilMethodBody body)
    {
        HashSet<CilInstruction> targets = new(ReferenceEqualityComparer.Instance);
        IEnumerable<ICilLabel?> labels = body.Instructions.SelectMany(instruction => instruction.Labels());
        labels = labels.Concat(body.ExceptionHandlers.SelectMany(handler => new[]
        {
            handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart
        }));

        foreach (var label in labels)
            if (label is CilInstructionLabel { Instruction: { } instruction })
                targets.Add(instruction);

        return targets;
    }

    private static bool Names(ICilLabel? label, CilInstruction target)
    {
        return label is CilInstructionLabel { Instruction: { } instruction } && ReferenceEquals(instruction, target);
    }
}
