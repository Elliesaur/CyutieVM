using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Makes the host allocate every object array the program creates.</summary>
internal sealed class ObjectArrayRewrite : SiteRewrite<CilInstruction>, IInputRewrite
{
    private static readonly CilInstructionPattern NewObjects = new(IsObject, CilCode.Newarr);

    public bool IsEnabled(RewriteContext context)
    {
        return HostObjectArrays.Decide(context);
    }

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(NewObjects.Matches);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        return body.Body.Instructions.Where(NewObjects.Matches);
    }

    // An array of references is zeroed even by `GC.AllocateUninitializedArray`.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction allocation)
    {
        var module = context.Module;
        var corlib = module.CorLibTypeFactory;
        var collector = new TypeReference(module, corlib.CorLibScope, "System", "GC");
        var item = new GenericParameterSignature(GenericParameterType.Method, 0);
        var allocate = new MemberReference(collector, "AllocateUninitializedArray",
            new MethodSignature(CallingConventionAttributes.Generic, new SzArrayTypeSignature(item),
                [corlib.Int32, corlib.Boolean]) { GenericParameterCount = 1 });

        allocation.Become(CilOpCodes.Ldc_I4_0, null);
        body.Instructions.Insert(body.Instructions.IndexOf(allocation) + 1,
            new CilInstruction(CilOpCodes.Call, allocate.MakeGenericInstanceMethod([corlib.Object])));
    }

    private static bool IsObject(object? operand)
    {
        return operand is ITypeDefOrRef type && type.ToTypeSignature(false).ElementType == ElementType.Object;
    }
}
