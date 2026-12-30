using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Reads the access width of the opcodes that carry it as a metadata token.</summary>
internal static class TokenAccessWidth
{
    internal static bool TryLoad(CilInstruction instruction, ILoweringContext context, out int bits, out bool signed)
    {
        bits = 0;
        signed = false;

        if (instruction.Operand is not ITypeDefOrRef token) return false;
        if (StoredScalar(token) is { NarrowsOnLoad: true } narrow)
        {
            // A 32-bit value is held sign-extended whatever its signedness.
            bits = narrow.Bits;
            signed = narrow.IsSigned || narrow.Bits == 32;
            return true;
        }

        return IsHandle(token) || context.IsOneCellArrayElement(instruction);
    }

    internal static bool TryStore(CilInstruction instruction, ILoweringContext context, out int bits)
    {
        bits = 0;

        if (instruction.Operand is not ITypeDefOrRef token) return false;
        if (StoredScalar(token) is { NarrowsOnStore: true } narrow)
        {
            bits = narrow.Bits;
            return true;
        }

        return IsHandle(token) || context.IsOneCellArrayElement(instruction);
    }

    /// <summary>
    ///     Determines whether a type is an immutable framework value stored as one cell containing its handle.
    /// </summary>
    internal static bool IsHandle(ITypeDefOrRef token)
    {
        return token.ResolveDefinition() is { IsValueType: true }
               && HostValueLocals.IsImmutableHostValue(token.ToTypeSignature(true));
    }

    private static CorLibScalar? StoredScalar(ITypeDefOrRef token)
    {
        return CorLibScalars.Of(token.EnumUnderlyingType() ?? (ITypeDescriptor)token);
    }
}
