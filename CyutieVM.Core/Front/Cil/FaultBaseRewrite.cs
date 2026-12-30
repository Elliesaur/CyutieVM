using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites a call of a framework exception base's parameterless constructor into a call of the one that takes the
///     default message.
/// </summary>
internal sealed class FaultBaseRewrite : SiteRewrite<CilInstruction>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Owner is { IsConstructor: true } && body.Instructions.Any(IsDefaultBaseCall);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        return body.Body.Instructions.Where(IsDefaultBaseCall);
    }

    // These parameterless constructors only pass a default message and a result code. The call is reused as the first
    // new instruction to keep branches to it valid.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction call)
    {
        var parameterless = (IMethodDescriptor)call.Operand!;
        var corlib = context.Module.CorLibTypeFactory;
        var message = new MemberReference(
            corlib.CorLibScope.CreateTypeReference("System", "Exception"),
            "get_Message",
            MethodSignature.CreateInstance(corlib.String));
        var taking = new MemberReference(
            (ITypeDefOrRef)parameterless.DeclaringType!,
            ".ctor",
            MethodSignature.CreateInstance(corlib.Void, [corlib.String]));

        call.Become(CilOpCodes.Newobj, parameterless);
        var at = body.Instructions.IndexOf(call);
        body.Instructions.InsertRange(at + 1,
        [
            new CilInstruction(CilOpCodes.Callvirt, message),
            new CilInstruction(CilOpCodes.Call, taking)
        ]);
    }

    private static bool IsDefaultBaseCall(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
               && callee.Name == ".ctor"
               && callee.Signature?.ParameterTypes.Count == 0
               && callee.DeclaringType is { } declaring
               && FrameworkBaseState.IsMessageBase(declaring as ITypeDefOrRef)
               && !declaring.IsTypeOf("System", "Exception");
    }
}
