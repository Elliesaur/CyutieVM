using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Keeps an instruction that needs a type whole.</summary>
internal sealed class StoredAccessRule : ILoweringRule
{
    public string Name => "carried-access";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
    [
        CilCode.Ldfld, CilCode.Stfld, CilCode.Ldflda,
        CilCode.Ldsfld, CilCode.Stsfld, CilCode.Ldsflda,
        CilCode.Newarr, CilCode.Ldlen,
        CilCode.Ldelem_I1, CilCode.Ldelem_U1, CilCode.Ldelem_I2, CilCode.Ldelem_U2,
        CilCode.Ldelem_I4, CilCode.Ldelem_U4, CilCode.Ldelem_I8, CilCode.Ldelem_I,
        CilCode.Ldelem_R4, CilCode.Ldelem_R8, CilCode.Ldelem_Ref, CilCode.Ldelem, CilCode.Ldelema,
        CilCode.Stelem_I1, CilCode.Stelem_I2, CilCode.Stelem_I4, CilCode.Stelem_I8,
        CilCode.Stelem_I, CilCode.Stelem_R4, CilCode.Stelem_R8, CilCode.Stelem_Ref, CilCode.Stelem,
        CilCode.Ldind_I1, CilCode.Ldind_U1, CilCode.Ldind_I2, CilCode.Ldind_U2,
        CilCode.Ldind_I4, CilCode.Ldind_U4, CilCode.Ldind_I8, CilCode.Ldind_I, CilCode.Ldind_Ref,
        CilCode.Ldind_R4, CilCode.Ldind_R8,
        CilCode.Stind_I1, CilCode.Stind_I2, CilCode.Stind_I4, CilCode.Stind_I8,
        CilCode.Stind_I, CilCode.Stind_Ref, CilCode.Stind_R4, CilCode.Stind_R8,
        CilCode.Ldobj, CilCode.Stobj, CilCode.Cpobj,
        CilCode.Castclass, CilCode.Isinst, CilCode.Unbox_Any, CilCode.Box
    ];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        return (context.Core.EmitStored(instruction, operands, ResultType(instruction)), Width.Int64);
    }

    private static TypeSignature? ResultType(CilInstruction instruction)
    {
        // A local's type is written into the body. Unresolved names are refused because a value type written as a class
        // is invalid.

        switch (instruction.OpCode.Code)
        {
            // These are typed later where the module and operands are known.
            case CilCode.Box:
            case CilCode.Ldelem_Ref:
            case CilCode.Ldind_Ref:
                return null;

            case CilCode.Newarr when instruction.Operand is ITypeDefOrRef element:
                return Named(instruction, element).MakeSzArrayType();

            case CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any or CilCode.Ldobj
                or CilCode.Ldelem when instruction.Operand is ITypeDefOrRef named:
                return Named(instruction, named);

            case CilCode.Ldfld or CilCode.Ldsfld when instruction.Operand is IFieldDescriptor field:
                return field.Signature?.FieldType;

            default:
                return null;
        }
    }

    private static TypeSignature Named(CilInstruction instruction, ITypeDefOrRef named)
    {
        // A specification needs no resolution because its signature is written as it is. Metadata tags classes and
        // value types differently.
        if (named is TypeSpecification { Signature: { } spelled }) return spelled;

        if (named is TypeDefinition definition) return named.ToTypeSignature(definition.IsValueType);
        if (CorLibScalars.Of(named) is not null) return named.ToTypeSignature(true);
        if (CorLibScalars.ElementTypeOf(named) is ElementType.String or ElementType.Object)
            return named.ToTypeSignature(false);

        throw new UnsupportedIlException(instruction,
            $"This module has no definition of the {named.FullName} that {instruction.OpCode.Code} names. Whether a "
            + "place holding it is a value type or a reference cannot be determined.");
    }
}
