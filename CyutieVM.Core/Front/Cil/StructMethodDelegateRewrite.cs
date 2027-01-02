using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces each delegate over a struct method with one over a class that contains a copy of the struct.
/// </summary>
internal sealed class StructMethodDelegateRewrite : SiteRewrite<IList<CilInstruction>>
{
    private static readonly SequencePattern<CilInstruction> StructDelegate =
        new CilInstructionPattern(operand => operand is TypeDefinition, CilCode.Box)
        + new CilInstructionPattern(operand => operand is MethodDefinition, CilCode.Ldftn)
        + new CilInstructionPattern(
            operand => DelegateShape.IsDelegateConstructor(operand as IMethodDescriptor), CilCode.Newobj);

    private readonly Dictionary<TypeDefinition, StructHolder> _holders = new(ReferenceEqualityComparer.Instance);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code == CilCode.Ldftn);
    }

    protected override IEnumerable<IList<CilInstruction>> Sites(RewriteContext context, LiftedBody body)
    {
        return InstructionWindows.Matching(body.Body.Instructions, StructDelegate)
            .Where(site => Wanted(
                context.Module, (TypeDefinition)site[0].Operand!, (MethodDefinition)site[1].Operand!));
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, IList<CilInstruction> site)
    {
        var (box, pointer) = (site[0], site[1]);
        var holder = HolderOf(context.Module, (TypeDefinition)box.Operand!);
        box.ReplaceWith(CilOpCodes.Call, holder.Factory);
        pointer.Operand = holder.Forward((MethodDefinition)pointer.Operand!);
    }

    private static bool Wanted(ModuleDefinition module, TypeDefinition shape, MethodDefinition target)
    {
        return shape is { IsValueType: true, IsEnum: false }
               && ReferenceEquals(shape.DeclaringModule, module)
               && shape.GenericParameters.Count == 0
               && ReferenceEquals(target.DeclaringType, shape)
               && !target.IsStatic
               && !target.IsVirtual
               && target.GenericParameters.Count == 0
               && target.Signature is not null;
    }

    private StructHolder HolderOf(ModuleDefinition module, TypeDefinition shape)
    {
        if (!_holders.TryGetValue(shape, out var holder))
            _holders[shape] = holder = StructHolder.Declare(module, shape, $"StructReceiver{_holders.Count}");

        return holder;
    }
}
