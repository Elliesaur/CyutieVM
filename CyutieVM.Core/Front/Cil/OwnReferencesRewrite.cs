using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces references to this module's members through its own assembly name with the member itself.
/// </summary>
internal sealed class OwnReferencesRewrite : SiteRewrite<(CilInstruction Instruction, object Own)>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(
            instruction => instruction.Operand is TypeReference or MemberReference or MethodSpecification);
    }

    protected override IEnumerable<(CilInstruction Instruction, object Own)> Sites(
        RewriteContext context, LiftedBody body)
    {
        foreach (var instruction in body.Body.Instructions)
            if (Own(context.Module, instruction.Operand) is { } own)
                yield return (instruction, own);
    }

    protected override void Rewrite(
        RewriteContext context, CilMethodBody body, (CilInstruction Instruction, object Own) site)
    {
        site.Instruction.Operand = site.Own;
    }

    private static object? Own(ModuleDefinition module, object? operand)
    {
        return operand switch
        {
            TypeReference type when type.TryResolve(module.RuntimeContext, out var defined)
                                    && ReferenceEquals(defined.DeclaringModule, module) => defined,
            MemberReference { DeclaringType: TypeReference } member
                when member.TryResolve(module.RuntimeContext, out var defined)
                     && defined is { DeclaringType.DeclaringModule: var owner }
                     && ReferenceEquals(owner, module) => defined,
            MethodSpecification { Method: { } generic, Signature: { } instance }
                when Own(module, generic) is IMethodDefOrRef defined => new MethodSpecification(defined, instance),
            _ => null
        };
    }
}
