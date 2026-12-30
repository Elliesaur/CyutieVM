using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Enters and exits a <see cref="Lock" /> itself where the program holds the <see cref="Lock.EnterScope" /> scope.
///     The host cannot return that scope value.
/// </summary>
internal sealed class LockScopeRewrite : SiteRewrite<LockScopeRewrite.Site>
{
    private const string LockName = "System.Threading.Lock";

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(IsEnterScope);
    }

    // A scope kept in a local that is only disposed.
    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var stack = body.Stack;
        foreach (var enter in body.Body.Instructions.Where(IsEnterScope))
        {
            if (stack.Consumers(enter) is not [{ Instruction: var store }]
                || !store.IsStloc()
                || store.GetLocalVariable(body.Body.LocalVariables) is not { } scope)
                continue;

            List<(CilInstruction Address, CilInstruction Dispose)> exits = [];
            var whole = true;
            foreach (var named in body.Body.Instructions.Where(instruction => Names(body.Body, instruction, scope)))
            {
                if (ReferenceEquals(named, store)) continue;

                if (named.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
                    && stack.Consumers(named) is [{ Instruction: var dispose }]
                    && IsScopeDispose(dispose))
                    exits.Add((named, dispose));
                else
                    whole = false;
            }

            if (whole) yield return new Site(enter, store, exits);
        }
    }

    // `lock.EnterScope()` kept in `scope` becomes `lock.Enter()` with the lock kept instead. Each `scope.Dispose()`
    // becomes `lock.Exit()`.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var module = context.Module;
        var locked = (IMethodDescriptor)site.Enter.Operand!;
        var type = locked.DeclaringType!.ToTypeDefOrRef()!;
        var held = body.Declare(new CilLocalVariable(type.ToTypeSignature(false)));
        var corlib = module.CorLibTypeFactory;
        var enter = new MemberReference(type, "Enter", MethodSignature.CreateInstance(corlib.Void));
        var exit = new MemberReference(type, "Exit", MethodSignature.CreateInstance(corlib.Void));

        // The call instruction becomes the dup so that a branch to it still copies the lock.
        var at = body.Instructions.IndexOf(site.Enter);
        site.Enter.Become(CilOpCodes.Dup, null);
        body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Stloc, held));
        body.Instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Callvirt, enter));
        site.Store.Become(CilOpCodes.Nop, null);
        foreach (var (address, dispose) in site.Exits)
        {
            address.Become(CilOpCodes.Ldloc, held);
            dispose.Become(CilOpCodes.Callvirt, exit);
        }
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static bool Names(CilMethodBody body, CilInstruction instruction, CilLocalVariable local)
    {
        return (instruction.IsLdloc() || instruction.IsStloc()
                                     || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
               && ReferenceEquals(instruction.GetLocalVariable(body.LocalVariables), local);
    }

    private static bool IsScopeDispose(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "Dispose" } callee }
               && callee.DeclaringType is { Name: "Scope", DeclaringType.FullName: LockName };
    }

    private static bool IsEnterScope(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && callee.Name == "EnterScope"
               && callee.DeclaringType?.FullName == LockName;
    }

    internal sealed record Site(
        CilInstruction Enter,
        CilInstruction Store,
        IReadOnlyList<(CilInstruction Address, CilInstruction Dispose)> Exits);
}
