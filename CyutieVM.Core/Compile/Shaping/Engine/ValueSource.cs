using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>An integer local or argument of a body that an expression may read.</summary>
internal sealed class ValueSource
{
    private readonly CilLocalVariable? _local;
    private readonly Parameter? _parameter;

    private ValueSource(CilLocalVariable? local, Parameter? parameter, StackWidth width)
    {
        _local = local;
        _parameter = parameter;
        Width = width;
    }

    public StackWidth Width { get; }

    public static ValueSource? Of(CilLocalVariable local)
    {
        var width = WidthOf(local.VariableType);

        return width is StackWidth.Other ? null : new ValueSource(local, null, width);
    }

    public static ValueSource? Of(Parameter parameter)
    {
        var width = WidthOf(parameter.ParameterType);

        return width is StackWidth.Other ? null : new ValueSource(null, parameter, width);
    }

    public MbaLeaf Leaf(StackWidth wanted)
    {
        return _local is not null
            ? MbaLeaf.Of(_local, Width, wanted)
            : MbaLeaf.Of(_parameter ?? throw new InvalidOperationException("A value source holds neither."), Width, wanted);
    }

    private static StackWidth WidthOf(TypeSignature type)
    {
        return type.ElementType switch
        {
            ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
                or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 => StackWidth.Narrow,
            ElementType.I8 or ElementType.U8 => StackWidth.Wide,
            _ => StackWidth.Other
        };
    }
}
