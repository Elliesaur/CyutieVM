using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces a null test on a boxed value with its fixed outcome because the box of a non-nullable value is never
///     null.
/// </summary>
internal sealed class ValueNullTestRewrite : SiteRewrite<ValueNullTestRewrite.NullTest>
{
    private static readonly CaptureGroup<CilInstruction> Box = new("box");
    private static readonly CaptureGroup<CilInstruction> Load = new("load");

    private static readonly CilInstructionPattern NullBranch = new(
        null, CilCode.Brtrue, CilCode.Brtrue_S, CilCode.Brfalse, CilCode.Brfalse_S);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(IsValueBox);
    }

    protected override IEnumerable<NullTest> Sites(RewriteContext context, LiftedBody body)
    {
        var box = new CilInstructionPattern(null, CilCode.Box);
        var test = ExpressionPattern.Instruction(NullBranch).WithArguments(body.Made(
            ExpressionPattern.Instruction(box)
                .WithArguments(body.Made(ExpressionPattern
                    .Instruction(new CilInstructionPattern(null, CilCode.Ldobj))
                    .WithAnyArguments()
                    .CaptureInstruction(Load)))
                .CaptureInstruction(Box)
            | ExpressionPattern.Instruction(box).WithAnyArguments().CaptureInstruction(Box)));

        foreach (var branch in body.Expressions.Where(expression => NullBranch.Matches(expression.Instruction)))
        {
            if (test.Match(branch) is not { IsSuccess: true } match) continue;

            var boxing = match.GetCaptures(Box)[0];
            if (!IsValueBox(boxing) || body.Stack.Consumers(boxing) is not [_]) continue;

            var load = match.GetCaptures(Load).FirstOrDefault() is { } read && body.Stack.Consumers(read) is [_]
                ? read
                : null;
            yield return new NullTest(boxing, branch.Instruction, load);
        }
    }

    // A load through an address that only feeds the box is dropped along with the box.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, NullTest test)
    {
        if (test.Load is { } load)
        {
            load.Become(CilOpCodes.Pop, null);
            test.Box.Become(CilOpCodes.Nop, null);
        }
        else
        {
            test.Box.Become(CilOpCodes.Pop, null);
        }

        if (test.Branch.OpCode.Code is CilCode.Brtrue or CilCode.Brtrue_S)
            test.Branch.Become(CilOpCodes.Br, test.Branch.Operand);
        else
            test.Branch.Become(CilOpCodes.Nop, null);
    }

    private static bool IsValueBox(CilInstruction instruction)
    {
        if (instruction.OpCode.Code != CilCode.Box || instruction.Operand is not ITypeDefOrRef boxed) return false;

        return boxed switch
        {
            TypeSpecification { Signature: GenericInstanceTypeSignature generic } =>
                generic.IsValueType && generic.GenericType.FullName != "System.Nullable`1",
            TypeSpecification => false,
            _ => boxed.ResolveDefinition() is { IsValueType: true }
        };
    }

    internal sealed record NullTest(CilInstruction Box, CilInstruction Branch, CilInstruction? Load);
}
