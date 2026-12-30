using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Splits each unbox of one of the program's enums between the engine's boxes and the host's.</summary>
internal sealed class EnumUnboxSplitRewrite : SiteRewrite<CilInstruction>, IInputRewrite
{
    private static readonly CilInstructionPattern Unboxes = new(IsOwnEnum, CilCode.Unbox_Any);

    /// <summary>Determines whether the build's engine gives the program objects the host made.</summary>
    public bool IsEnabled(RewriteContext context)
    {
        return TargetEngine.HasObjectHolders(context.Options);
    }

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(Unboxes.Matches);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        return body.Body.Instructions.Where(Unboxes.Matches);
    }

    // The box is stored in a local, tested and unboxed on one of two branches that mark whose value it is. The unbox
    // instruction is reused as the first store to keep branches to it valid.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction unbox)
    {
        var module = context.Module;
        var enumeration = (TypeDefinition)unbox.Operand!;
        var box = body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Object));
        var done = new CilInstruction(CilOpCodes.Nop);
        var hosted = new CilInstruction(CilOpCodes.Ldloc, box);

        unbox.Become(CilOpCodes.Stloc, box);
        body.Instructions.InsertRange(body.Instructions.IndexOf(unbox) + 1,
        [
            new CilInstruction(CilOpCodes.Ldloc, box),
            new CilInstruction(CilOpCodes.Isinst, enumeration),
            new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(hosted)),
            new CilInstruction(CilOpCodes.Ldloc, box),
            new CilInstruction(CilOpCodes.Call, HostObjectMark.OwnedBy(module)),
            new CilInstruction(CilOpCodes.Unbox_Any, enumeration),
            new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)),
            hosted,
            new CilInstruction(CilOpCodes.Call, HostObjectMark.HeldBy(module)),
            new CilInstruction(CilOpCodes.Unbox_Any, enumeration),
            done
        ]);
    }

    private static bool IsOwnEnum(object? operand)
    {
        return operand is TypeDefinition { IsEnum: true };
    }
}
