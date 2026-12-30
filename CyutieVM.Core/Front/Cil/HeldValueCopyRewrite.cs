using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Copies a boxed framework value on each read by value if the program changes its type in place.</summary>
internal sealed class HeldValueCopyRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        CilMethodBody[] bodies =
        [
            .. context.Module.GetAllTypes()
                .SelectMany(type => type.Methods)
                .Select(method => method.CilMethodBody)
                .OfType<CilMethodBody>()
        ];

        var changed = ChangedInPlace(bodies);
        if (changed.Count == 0) return;

        foreach (var body in bodies) Copy(body, changed);
    }

    // Reading a boxed value by value only passes the handle. Boxing the value and unboxing it into a new box makes a
    // real copy.
    private static void Copy(CilMethodBody body, IReadOnlySet<TypeSignature> changed)
    {
        var instructions = body.Instructions;
        var copied = false;
        for (var at = instructions.Count - 1; at >= 0; at--)
        {
            if (!IsReadByValue(instructions[at])) continue;
            if (StackProducers.TypeOf(instructions[at], body) is not { } read || !changed.Contains(read)) continue;

            var type = read.ToTypeDefOrRef();
            instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Box, type));
            instructions.Insert(at + 2, new CilInstruction(CilOpCodes.Unbox_Any, type));
            copied = true;
        }

        if (copied) body.SizeBranches();
    }

    // A value is changed in place through its address. Its type's members, reference parameters and initobj each take
    // one.
    private static HashSet<TypeSignature> ChangedInPlace(IEnumerable<CilMethodBody> bodies)
    {
        return bodies.SelectMany(body => body.Instructions)
            .SelectMany(AddressedTypes)
            .OfType<TypeSignature>()
            .Where(IsMutableHeld)
            .ToHashSet(SignatureComparer.Default);
    }

    private static bool IsMutableHeld(TypeSignature type)
    {
        return HostValueLocals.IsHostSlotType(type)
               && !HostValueLocals.IsImmutableHostValue(type)
               && !AsyncBuilderMarshal.IsBuilder(type.ToTypeDefOrRef());
    }

    private static IEnumerable<TypeSignature?> AddressedTypes(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is CilCode.Constrained or CilCode.Initobj
            && instruction.Operand is ITypeDefOrRef operand)
            return [operand.ToResolvedSignature()];

        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || instruction.Operand is not IMethodDescriptor callee
            || callee is not { Signature: { } signature, DeclaringType: ITypeDefOrRef declaring })
            return [];

        var context = GenericContext.FromMethod(callee);
        IEnumerable<TypeSignature?> passed = signature.ParameterTypes
            .OfType<ByReferenceTypeSignature>()
            .Select(parameter => parameter.BaseType.InstantiateGenericTypes(context));

        return signature.HasThis ? passed.Append(declaring.ToResolvedSignature()) : passed;
    }

    private static bool IsReadByValue(CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsLdarg()
                                     || instruction.OpCode.Code is CilCode.Ldfld or CilCode.Ldsfld or CilCode.Ldelem
                                         or CilCode.Ldobj;
    }
}
