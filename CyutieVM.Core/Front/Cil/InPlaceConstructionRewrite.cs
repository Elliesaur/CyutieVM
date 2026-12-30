using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites an in place construction of a framework value in a local into a construction and a store. Only a store
///     can write a local the host holds.
/// </summary>
internal sealed class InPlaceConstructionRewrite
    : SiteRewrite<(CilInstruction Address, CilInstruction Construction, CilLocalVariable Local)>
{
    private static readonly CilInstructionPattern HostValueAddress = new(
        operand => operand is CilLocalVariable local && IsHostValueLocal(local), CilCode.Ldloca, CilCode.Ldloca_S);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.LocalVariables.Any(IsHostValueLocal);
    }

    protected override IEnumerable<(CilInstruction Address, CilInstruction Construction, CilLocalVariable Local)>
        Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var address in body.Body.Instructions.Where(HostValueAddress.Matches))
        {
            var local = (CilLocalVariable)address.Operand!;
            if (Construction(body.Stack, address, local) is { } construction)
                yield return (address, construction, local);
        }
    }

    protected override void Rewrite(
        RewriteContext context, CilMethodBody body,
        (CilInstruction Address, CilInstruction Construction, CilLocalVariable Local) site)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        site.Address.Become(CilOpCodes.Nop, null);
        site.Construction.Become(CilOpCodes.Newobj, site.Construction.Operand);
        instructions.Insert(
            instructions.IndexOf(site.Construction) + 1, new CilInstruction(CilOpCodes.Stloc, site.Local));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.Instructions.OptimizeMacros();
    }

    // A ref struct cannot be boxed and the host never holds one.
    private static bool IsHostValueLocal(CilLocalVariable local)
    {
        if (!HostValueLocals.IsHostSlotType(local.VariableType)) return false;
        if (local.VariableType.GetUnderlyingTypeDefOrRef() is not { } named) return false;

        return named.ResolveDefinition() is { IsByRefLike: false };
    }

    private static CilInstruction? Construction(StackProducers stack, CilInstruction address, CilLocalVariable local)
    {
        if (stack.Consumers(address) is not [var use]) return null;

        var call = use.Instruction;
        return call.OpCode.Code == CilCode.Call
               && call.Operand is IMethodDescriptor { Name.Value: ".ctor" } constructor
               && HostValueLocals.IsHostReceiverCall(constructor, local)
               && stack.Pops(call) == use.Depth + 1
            ? call
            : null;
    }
}
