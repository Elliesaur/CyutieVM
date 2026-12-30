using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Stores a struct value in a local where an instruction duplicates it.</summary>
internal sealed class StructDupRewrite : SiteRewrite<(CilInstruction Dup, TypeSignature Held)>
{
    private static readonly CaptureGroup<CilInstruction> Duplicated = new("duplicated");

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code == CilCode.Dup);
    }

    protected override IEnumerable<(CilInstruction Dup, TypeSignature Held)> Sites(
        RewriteContext context, LiftedBody body)
    {
        var dup = ExpressionPattern.Instruction(new CilInstructionPattern(null, CilCode.Dup))
            .WithArguments(body.Made(ExpressionPattern.Instruction<CilInstruction>()
                .WithAnyArguments()
                .CaptureInstruction(Duplicated)));

        foreach (var duplicating in body.Expressions)
        {
            if (dup.Match(duplicating) is not { IsSuccess: true } match) continue;

            if (HeldType(match.GetCaptures(Duplicated)[0], body.Body) is TypeDefOrRefSignature
                {
                    Type: TypeDefinition { IsValueType: true, IsEnum: false }
                } held)
                yield return (duplicating.Instruction, held);
        }
    }

    protected override void Rewrite(
        RewriteContext context, CilMethodBody body, (CilInstruction Dup, TypeSignature Held) site)
    {
        var instructions = body.Instructions;
        var at = instructions.IndexOf(site.Dup);
        var local = body.Declare(new CilLocalVariable(site.Held));
        site.Dup.Become(CilOpCodes.Stloc, local);
        instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Ldloc, local));
        instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Ldloc, local));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static TypeSignature? HeldType(CilInstruction producer, CilMethodBody body)
    {
        return producer is
        {
            OpCode.Code: CilCode.Ldelem or CilCode.Ldobj, Operand: TypeDefinition { IsValueType: true } read
        }
            ? read.ToTypeSignature(true)
            : StackProducers.TypeOf(producer, body);
    }
}
