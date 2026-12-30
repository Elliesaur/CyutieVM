using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Turns a constrained call on a value type of the module into a direct call of the member the type provides.
/// </summary>
internal sealed class ConstrainedValueCallRewrite : SiteRewrite<(IList<CilInstruction> Call, MethodDefinition Own)>
{
    // A constrained prefix and a callvirt on a value type of the program's own.
    private static readonly SequencePattern<CilInstruction> ConstrainedCall =
        new CilInstructionPattern(operand => operand is TypeDefinition { IsValueType: true }, CilCode.Constrained)
        + new CilInstructionPattern(operand => operand is IMethodDescriptor, CilCode.Callvirt);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code == CilCode.Constrained);
    }

    protected override IEnumerable<(IList<CilInstruction> Call, MethodDefinition Own)> Sites(
        RewriteContext context, LiftedBody body)
    {
        foreach (var call in InstructionWindows.Matching(body.Body.Instructions, ConstrainedCall))
            if (Implementation((TypeDefinition)call[0].Operand!, (IMethodDescriptor)call[1].Operand!) is { } own)
                yield return (call, own);
    }

    // The prefix becomes a nop because a branch may target it.
    protected override void Rewrite(
        RewriteContext context, CilMethodBody body, (IList<CilInstruction> Call, MethodDefinition Own) site)
    {
        site.Call[0].Become(CilOpCodes.Nop, null);
        site.Call[1].Become(CilOpCodes.Call, site.Own);
    }

    // An explicit implementation is listed in the type's implementation map. Otherwise the type's own virtual method
    // with the same name and parameters is used. The callee's declaring instantiation is applied to them.
    private static MethodDefinition? Implementation(TypeDefinition owner, IMethodDescriptor callee)
    {
        foreach (var mapped in owner.MethodImplementations)
            if (mapped.Declaration is { } declaration && SignatureComparer.Default.Equals(declaration, callee)
                                                      && mapped.Body is MethodDefinition body)
                return body;

        if (callee.Signature is not { } wanted) return null;

        var context = GenericContext.FromMethod(callee);
        TypeSignature[] parameters = [.. wanted.ParameterTypes.Select(type => type.InstantiateGenericTypes(context))];

        return owner.Methods.FirstOrDefault(candidate =>
            candidate is { IsVirtual: true, IsStatic: false }
            && candidate.Name == callee.Name
            && candidate.Signature is { } signature
            && signature.ParameterTypes.SequenceEqual(parameters, SignatureComparer.Default));
    }
}
