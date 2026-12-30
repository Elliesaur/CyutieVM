using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Sets the flag of a <c>lock</c> statement after entering the monitor because the engine passes the host no
///     address.
/// </summary>
internal sealed class MonitorEnterRewrite : SiteRewrite<MonitorEnterRewrite.Site>, IInputRewrite
{
    public bool IsEnabled(RewriteContext context)
    {
        return MonitorLocks.Decide(context);
    }

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => FlaggedEnter(instruction) is not null);
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var call in body.Body.Instructions)
            if (FlaggedEnter(call) is { } enter && body.Stack.FindSoleAddress(call, 0) is { } flag)
                yield return new Site(call, enter, flag);
    }

    // `Enter(o, ref taken)` becomes `Enter(o)` followed by `taken = true`. `TryEnter(o, timeout, ref taken)` stores
    // what `TryEnter(o, timeout)` returns.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var flag = site.Flag;
        var store = flag.Operand is CilLocalVariable local
            ? new CilInstruction(CilOpCodes.Stloc, local)
            : new CilInstruction(CilOpCodes.Starg, flag.Operand);

        var name = site.Enter.Name!.Value;
        List<Type> taken = [typeof(object), .. site.Enter.Signature!.ParameterTypes.Skip(1).SkipLast(1).Select(TypeOf)];
        var plain = context.Module.DefaultImporter.ImportMethod(
            typeof(Monitor).GetMethod(name, [.. taken])
            ?? throw new InvalidOperationException($"Monitor.{name} has no overload without the flag."));

        flag.Become(CilOpCodes.Nop, null);
        site.Call.Operand = plain;
        var at = body.Instructions.IndexOf(site.Call);
        if (name == nameof(Monitor.Enter)) body.Instructions.Insert(++at, new CilInstruction(CilOpCodes.Ldc_I4_1));
        body.Instructions.Insert(++at, store);
    }

    private static IMethodDescriptor? FlaggedEnter(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
               && callee.DeclaringType?.FullName == "System.Threading.Monitor"
               && callee.Name?.ToString() is nameof(Monitor.Enter) or nameof(Monitor.TryEnter)
               && callee.Signature?.ParameterTypes is [_, .., ByReferenceTypeSignature]
            ? callee
            : null;
    }

    private static Type TypeOf(TypeSignature parameter)
    {
        return parameter.ElementType switch
        {
            ElementType.I4 => typeof(int),
            _ when parameter.IsTypeOf("System", "TimeSpan") => typeof(TimeSpan),
            _ => throw new InvalidOperationException($"Monitor takes no timeout of type {parameter.FullName}.")
        };
    }

    internal sealed record Site(CilInstruction Call, IMethodDescriptor Enter, CilInstruction Flag);
}
