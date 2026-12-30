using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Front.Cil;

internal static class BuilderLowering
{
    /// <summary>
    ///     Returns the digit count, mask and sign bit used to write a whole number appended to a builder.
    /// </summary>
    internal static (int Most, long Mask, long SignBit)? WholeNumber(ITypeDescriptor? type)
    {
        if (CorLibScalars.Of(type) is not { IsNumber: true, IsFloat: false, IsNative: false } scalar) return null;

        var mask = scalar.Bits == 64 ? -1L : (1L << scalar.Bits) - 1;
        var signBit = !scalar.IsSigned ? 0 : scalar.Bits == 64 ? long.MinValue : 1L << (scalar.Bits - 1);
        var largest = scalar.IsSigned ? 1UL << (scalar.Bits - 1) : ulong.MaxValue >> (64 - scalar.Bits);

        return (largest.ToString(CultureInfo.InvariantCulture).Length, mask, signBit);
    }

    internal static EClassId? TryLowerBuilderMember(
        IMethodDescriptor? callee, EClassId[] args, LiftCore core)
    {
        if (args.Length == 0 || !core.IsTrackedBuilder(args[0])) return null;

        // Object is accepted too because csc declares the call that reads a builder's text on it.
        if (callee?.DeclaringType is not { } owner
            || !(FrameworkTypes.IsStringBuilder(owner) || owner.IsTypeOf("System", "Object")))
            return null;

        return callee.Name?.ToString() switch
        {
            "Append" when args.Length == 2 && TakesParameter(callee, ElementType.String)
                => core.AppendLiteral(args[0], args[1]),
            "Append" when args.Length == 2 && TakesParameter(callee, ElementType.Char)
                => core.AppendCharacter(args[0], args[1]),
            "Append" when args.Length == 2 && TakesParameter(callee, ElementType.Boolean)
                => core.AppendTruth(args[0], args[1]),
            "Append" when args.Length == 2 && WholeNumberTaken(callee) is { } width
                => core.AppendNumber(args[0], args[1], width.Most, width.Mask, width.SignBit),
            "ToString" when args.Length == 1 && callee.Signature is { ParameterTypes.Count: 0 }
                => core.BuildText(args[0]),
            _ => null
        };
    }

    private static (int Most, long Mask, long SignBit)? WholeNumberTaken(IMethodDescriptor callee)
    {
        return callee.Signature is { ParameterTypes.Count: 1 } signature
            ? WholeNumber(signature.ParameterTypes[0])
            : null;
    }

    private static bool TakesParameter(IMethodDescriptor callee, ElementType parameter)
    {
        return callee.Signature is { ParameterTypes.Count: 1 } signature
               && CorLibScalars.ElementTypeOf(signature.ParameterTypes[0]) == parameter;
    }
}
