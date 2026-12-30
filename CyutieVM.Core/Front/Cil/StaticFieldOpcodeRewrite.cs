using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites an instance field opcode on a static field into the static opcode.</summary>
internal sealed class StaticFieldOpcodeRewrite : SiteRewrite<CilInstruction>
{
    private static readonly CilCode[] InstanceAccess = [CilCode.Ldfld, CilCode.Ldflda, CilCode.Stfld];

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => InstanceAccess.Contains(instruction.OpCode.Code));
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        var access = new CilInstructionPattern(
            operand => operand is IFieldDescriptor field && IsStatic(context.Module, field), InstanceAccess);

        return body.Body.Instructions.Where(access.Matches);
    }

    // The CLR discards the object and it is popped here. A stored value sits above the object. The instruction itself
    // is kept because a branch may target it.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction access)
    {
        var code = body.Instructions;
        var field = (IFieldDescriptor)access.Operand!;
        if (access.OpCode.Code == CilCode.Stfld)
        {
            access.ReplaceWith(CilOpCodes.Stsfld, field);
            code.Insert(code.IndexOf(access) + 1, CilOpCodes.Pop);
            return;
        }

        var load = access.OpCode.Code == CilCode.Ldfld ? CilOpCodes.Ldsfld : CilOpCodes.Ldsflda;
        access.ReplaceWith(CilOpCodes.Pop);
        code.Insert(code.IndexOf(access) + 1, load, field);
    }

    private static bool IsStatic(ModuleDefinition module, IFieldDescriptor field)
    {
        field.Resolve(module.RuntimeContext, out var definition);

        return definition is { IsStatic: true };
    }
}
