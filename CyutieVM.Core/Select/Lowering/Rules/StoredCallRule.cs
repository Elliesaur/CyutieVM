using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal sealed class StoredCallRule : ILoweringRule
{
    public string Name => "carried-call";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
        [CilCode.Call, CilCode.Callvirt, CilCode.Newobj];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        return (context.Core.EmitStored(instruction, operands, ResultType(instruction)), Width.Int64);
    }

    private static TypeSignature Constructed(CilInstruction instruction, IMethodDescriptor callee)
    {
        if (callee.DeclaringType is not ITypeDefOrRef declaring)
            throw new UnsupportedIlException(instruction,
                "A newobj naming no type this module can write cannot be stored.");

        return declaring.ToTypeSignature(declaring is TypeDefinition { IsValueType: true });
    }

    private static AsmResolver.DotNet.Signatures.GenericContext Instantiation(IMethodDescriptor callee)
    {
        var declaring = callee.DeclaringType is TypeSpecification specification
                        && specification.Signature is GenericInstanceTypeSignature instance
            ? instance
            : null;

        var arguments = callee is MethodSpecification { Signature: { } spelled } ? spelled : null;
        return new AsmResolver.DotNet.Signatures.GenericContext(declaring, arguments);
    }

    private static bool Open(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            TypeSpecificationSignature specification => Open(specification.BaseType),
            GenericInstanceTypeSignature instance => instance.TypeArguments.Any(Open),
            _ => false
        };
    }

    private static bool Restricted(TypeSignature type)
    {
        if (type.ElementType is ElementType.Ptr or ElementType.ByRef or ElementType.FnPtr
            or ElementType.TypedByRef)
            return true;

        if (FrameworkTypes.NamedType(type) is { } named
            && (named.IsTypeOf("System", "Span`1") || named.IsTypeOf("System", "ReadOnlySpan`1")
                || named.IsTypeOf("System", "TypedReference")))
            return true;

        return type.ToTypeDefOrRef() is TypeDefinition { IsByRefLike: true };
    }

    private static TypeSignature? ResultType(CilInstruction instruction)
    {
        if (instruction.Operand is not IMethodDescriptor callee || callee.Signature is not { } signature)
            throw new UnsupportedIlException(instruction,
                "A call with no resolvable signature cannot be stored because its result type gives the type of the "
                + "local that holds it.");

        var site = Instantiation(callee);
        var returned = instruction.OpCode.Code == CilCode.Newobj
            ? Constructed(instruction, callee)
            : signature.ReturnType.InstantiateGenericTypes(site);

        if (Open(returned))
            throw new UnsupportedIlException(instruction,
                $"'{callee.Name}' returns a type naming a generic parameter the site does not instantiate. That refers "
                + "to a row no module has.");

        if (Restricted(returned)
            || signature.ParameterTypes.Any(p => Restricted(p.InstantiateGenericTypes(site))))
            throw new UnsupportedIlException(instruction,
                $"'{callee.Name}' names a by ref like type that no local this writer declares may outlive.");

        return returned.ElementType switch
        {
            ElementType.Void => null,
            ElementType.Ptr or ElementType.ByRef or ElementType.FnPtr or ElementType.TypedByRef =>
                throw new UnsupportedIlException(instruction,
                    $"No local this writer declares can hold the pointer that '{callee.Name}' returns."),
            _ => returned
        };
    }
}
