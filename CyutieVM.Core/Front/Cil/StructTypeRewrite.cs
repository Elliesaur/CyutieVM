using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces <c>GetType()</c> on a struct boxed only for that call with <c>typeof</c>. The box would pass an engine
///     value to the host.
/// </summary>
internal sealed class StructTypeRewrite : SiteRewrite<StructTypeRewrite.Site>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(IsGetType);
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var call in body.Body.Instructions.Where(IsGetType))
            if (body.Stack.Find(call, 0) is
                {
                    OpCode.Code: CilCode.Box, Operand: TypeDefinition { IsValueType: true } boxed
                } box
                && ReferenceEquals(boxed.DeclaringModule, context.Module)
                && body.Stack.Consumers(box) is [{ Instruction: var only }]
                && ReferenceEquals(only, call))
                yield return new Site(box, call, boxed);
    }

    // The box becomes a pop and the call becomes `typeof(S)`.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var typeOf = context.Module.DefaultImporter.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);

        site.Box.Become(CilOpCodes.Pop, null);
        site.Call.Become(CilOpCodes.Ldtoken, site.Type);
        body.Instructions.Insert(body.Instructions.IndexOf(site.Call) + 1,
            new CilInstruction(CilOpCodes.Call, typeOf));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static bool IsGetType(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && ReflectionSiteLowering.IsObjectGetType(callee);
    }

    internal sealed record Site(CilInstruction Box, CilInstruction Call, TypeDefinition Type);
}
