using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Writes a list through its indexer where the program writes it through <c>CollectionsMarshal.AsSpan</c>. The
///     engine holds no reference into the host's memory.
/// </summary>
internal sealed class ListSpanRewrite : SiteRewrite<ListSpanRewrite.Site>
{
    private const string CopiesName = "ListCopies";

    private TypeDefinition? _copies;

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(IsAsSpan);
    }

    // Matches a span in a local that is only indexed or asked for its length. Each element is read or written
    // immediately.
    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var stack = body.Stack;
        foreach (var call in body.Body.Instructions.Where(IsAsSpan))
        {
            if (stack.Consumers(call) is not [{ Instruction: var store }]
                || !store.IsStloc()
                || store.GetLocalVariable(body.Body.LocalVariables) is not { } span
                || ListOf(call) is not { } list)
                continue;

            List<Use> uses = [];
            var whole = true;
            foreach (var named in body.Body.Instructions.Where(instruction => Names(body.Body, instruction, span)))
            {
                if (ReferenceEquals(named, store)) continue;

                if (UseOf(stack, named) is { } use) uses.Add(use);
                else whole = false;
            }

            if (whole) yield return new Site(call, store, list, uses);
        }
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var held = body.Declare(new CilLocalVariable(site.List));
        var corlib = context.Module.CorLibTypeFactory;
        var item = new GenericParameterSignature(GenericParameterType.Type, 0);
        var owner = new TypeSpecification(site.List);
        var read = new MemberReference(owner, "get_Item", MethodSignature.CreateInstance(item, [corlib.Int32]));
        var written = new MemberReference(owner, "set_Item",
            MethodSignature.CreateInstance(corlib.Void, [corlib.Int32, item]));
        var count = new MemberReference(owner, "get_Count", MethodSignature.CreateInstance(corlib.Int32));

        site.AsSpan.Become(CilOpCodes.Stloc, held);
        site.Store.Become(CilOpCodes.Nop, null);
        foreach (var use in site.Uses)
        {
            use.Address.Become(CilOpCodes.Ldloc, held);
            if (use.Access is null)
            {
                use.Member.Become(CilOpCodes.Callvirt, count);
                continue;
            }

            use.Member.Become(CilOpCodes.Nop, null);
            if (use.Source is { } source)
            {
                // `source.CopyTo(span.Slice(start, length))` is `CopyRange(source, list, start, length)`.
                source.BecomeValueLoad();
                use.Access.Become(CilOpCodes.Call, CopyRange(context.Module, site.List.TypeArguments[0]));
                continue;
            }

            use.Access.Become(CilOpCodes.Callvirt, IsStore(use.Access) ? written : read);
        }
    }

    private IMethodDescriptor CopyRange(ModuleDefinition module, TypeSignature element)
    {
        _copies ??= RoutineCloner.Add(module, CopiesName, typeof(ListRoutines),
            new HashSet<string>([nameof(ListRoutines.CopyRange)], StringComparer.Ordinal));

        return RoutineCloner.FindMethod(_copies, nameof(ListRoutines.CopyRange)).MakeGenericInstanceMethod([element]);
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static bool IsAsSpan(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "AsSpan" } callee }
               && callee.DeclaringType?.IsTypeOf("System.Runtime.InteropServices", "CollectionsMarshal") == true;
    }

    private static GenericInstanceTypeSignature? ListOf(CilInstruction call)
    {
        var callee = (IMethodDescriptor)call.Operand!;

        return callee.Signature?.ParameterTypes is [var taken]
               && taken.InstantiateGenericTypes(GenericContext.FromMethod(callee)) is GenericInstanceTypeSignature list
               && list.GenericType.IsTypeOf("System.Collections.Generic", "List`1")
            ? list
            : null;
    }

    private static bool Names(CilMethodBody body, CilInstruction instruction, CilLocalVariable span)
    {
        return (instruction.IsLdloc() || instruction.IsStloc() || instruction.OpCode.Code is CilCode.Ldloca
                   or CilCode.Ldloca_S)
               && ReferenceEquals(instruction.GetLocalVariable(body.LocalVariables), span);
    }

    // Matches `span[i] = value`, `value = span[i]`, `span.Length` or `source.CopyTo(span.Slice(start, length))`.
    private static Use? UseOf(StackProducers stack, CilInstruction address)
    {
        if (address.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S)
            || stack.Consumers(address) is not [{ Instruction: { OpCode.Code: CilCode.Call } member }]
            || member.Operand is not IMethodDescriptor
            {
                Name.Value: var name, DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature span }
            }
            || !span.GenericType.IsTypeOf("System", "Span`1"))
            return null;

        if (name == "get_Length") return new Use(address, member, null, null);
        if (stack.Consumers(member) is not [{ Instruction: var access, Depth: var depth }]) return null;

        if (name == "Slice")
            return depth == 0 && IsCopyTo(access) && stack.FindSoleAddress(access, 1) is { } source
                ? new Use(address, member, access, source)
                : null;

        return name == "get_Item" && ((IsStore(access) && depth == 1) || (IsLoad(access) && depth == 0))
            ? new Use(address, member, access, null)
            : null;
    }

    private static bool IsCopyTo(CilInstruction access)
    {
        return access is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "CopyTo" } copy }
               && copy.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature source }
               && source.GenericType.IsTypeOf("System", "ReadOnlySpan`1");
    }

    private static bool IsStore(CilInstruction access)
    {
        return access.OpCode.Code is CilCode.Stobj or CilCode.Stind_Ref or CilCode.Stind_I or CilCode.Stind_I1
            or CilCode.Stind_I2 or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8;
    }

    private static bool IsLoad(CilInstruction access)
    {
        return access.OpCode.Code is CilCode.Ldobj or CilCode.Ldind_Ref or CilCode.Ldind_I or CilCode.Ldind_I1
            or CilCode.Ldind_U1 or CilCode.Ldind_I2 or CilCode.Ldind_U2 or CilCode.Ldind_I4 or CilCode.Ldind_U4
            or CilCode.Ldind_I8 or CilCode.Ldind_R4 or CilCode.Ldind_R8;
    }

    internal sealed record Site(CilInstruction AsSpan, CilInstruction Store, GenericInstanceTypeSignature List,
        IReadOnlyList<Use> Uses);

    /// <summary>
    ///     <c>Access</c> is <c>null</c> for a length read. <c>Source</c> is the address of the span a copy reads.
    /// </summary>
    internal sealed record Use(
        CilInstruction Address, CilInstruction Member, CilInstruction? Access, CilInstruction? Source);
}
