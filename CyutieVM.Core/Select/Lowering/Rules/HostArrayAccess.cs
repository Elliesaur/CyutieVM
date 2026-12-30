using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal static class HostArrayAccess
{
    public static (EClassId Id, Width Width)? Lower(
        ILoweringContext context, CilInstruction instruction, ReadOnlySpan<EClassId> operands)
    {
        var core = context.Core;
        var corlib = core.Module?.CorLibTypeFactory
                     ?? throw context.Unsupported(
                         instruction, "An array the host made is read here and this lowering holds no module.");

        if (instruction.OpCode.Code is CilCode.Ldelema)
            throw context.Unsupported(
                instruction,
                "The address of an element of an array the host made points into memory this machine does "
                + "not share.");

        var (element, width) = instruction.OpCode.Code switch
        {
            CilCode.Ldelem_I1 or CilCode.Stelem_I1 => ((TypeSignature)corlib.SByte, Width.Int32),
            CilCode.Ldelem_U1 => (corlib.Byte, Width.Int32),
            CilCode.Ldelem_I2 or CilCode.Stelem_I2 => (corlib.Int16, Width.Int32),
            CilCode.Ldelem_U2 => (corlib.Char, Width.Int32),
            CilCode.Ldelem_I4 or CilCode.Stelem_I4 => (corlib.Int32, Width.Int32),
            CilCode.Ldelem_U4 => (corlib.UInt32, Width.Int32),
            CilCode.Ldelem_I8 or CilCode.Stelem_I8 => (corlib.Int64, Width.Int64),
            CilCode.Ldelem_I or CilCode.Stelem_I => (corlib.IntPtr, Width.Int64),
            CilCode.Ldelem_R4 or CilCode.Stelem_R4 => (corlib.Single, Width.Single),
            CilCode.Ldelem_R8 or CilCode.Stelem_R8 => (corlib.Double, Width.Double),
            CilCode.Ldelem_Ref => (ReferenceElement(context, instruction, corlib), Width.Int64),
            CilCode.Stelem_Ref => (corlib.Object, Width.Int64),
            CilCode.Ldelem or CilCode.Stelem => Named(context, instruction),
            _ => throw context.Unsupported(
                instruction,
                $"{instruction.OpCode.Code} on an array the host made is not an element access this lowering "
                + "reads.")
        };

        if (instruction.OpCode.Code is CilCode.Stelem_I1 or CilCode.Stelem_I2 or CilCode.Stelem_I4
            or CilCode.Stelem_I8 or CilCode.Stelem_I or CilCode.Stelem_R4 or CilCode.Stelem_R8
            or CilCode.Stelem_Ref or CilCode.Stelem)
        {
            // The host cannot read an array this machine made. An array literal that nothing else reaches is converted
            // to a host array before it is stored.
            var stored = operands[2];
            if (instruction.OpCode.Code == CilCode.Stelem_Ref && context.IsEngineArray(stored))
                stored = (context.HostedLiteralOf(instruction) is { } literal
                             ? core.EmitArrayOut(stored, literal)
                             : null)
                         ?? throw context.Unsupported(
                             instruction,
                             "An array this program made is stored into an array the host made. The host cannot read "
                             + "it.");

            core.EmitHostArrayStore(operands[0], operands[1], stored, element);

            return null;
        }

        return (core.EmitHostArrayElement(operands[0], operands[1], element), width);
    }

    // Only an array element keeps its declared type because it is always the host's. An object element might be one of
    // this machine's.
    private static TypeSignature ReferenceElement(
        ILoweringContext context, CilInstruction instruction, CorLibTypeFactory corlib)
    {
        return context.ArrayElementTypeOf(instruction) is SzArrayTypeSignature array ? array : corlib.Object;
    }

    private static (TypeSignature Element, Width Width) Named(ILoweringContext context, CilInstruction instruction)
    {
        if (instruction.Operand is not ITypeDefOrRef named || named is TypeDefinition)
            throw context.Unsupported(
                instruction,
                "An array the host made is read here as holding a type this module declares. The host holds no values "
                + "of that type.");

        named.Resolve((named as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);
        var element = named.ToTypeSignature(definition?.IsValueType ?? false);
        var width = element.ElementType switch
        {
            ElementType.R4 => Width.Single,
            ElementType.R8 => Width.Double,
            ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1 or ElementType.I2
                or ElementType.U2 or ElementType.I4 or ElementType.U4 => Width.Int32,
            _ => Width.Int64
        };

        return (element, width);
    }
}
