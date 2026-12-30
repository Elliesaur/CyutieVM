using CyutieVM.Core.Values;

namespace CyutieVM.Core.Passes.Analyses;

/// <summary>What is known about the constant of a value. Arithmetic over a 32-bit one wraps at 32 bits.</summary>
internal readonly record struct ConstantFact(ConstantKind Kind, Value Value, bool IsInt32)
{
    public static readonly ConstantFact Top = new(ConstantKind.Top, default, false);
    public static readonly ConstantFact Bottom = new(ConstantKind.Bottom, default, false);

    public static ConstantFact Const(Value value, bool isInt32)
    {
        return new ConstantFact(ConstantKind.Constant, value, isInt32);
    }

    public static ConstantFact Meet(ConstantFact a, ConstantFact b)
    {
        if (a.Kind == ConstantKind.Top) return b;
        if (b.Kind == ConstantKind.Top) return a;
        if (a.Kind == ConstantKind.Bottom || b.Kind == ConstantKind.Bottom) return Bottom;

        return a.Value.Equals(b.Value) && a.IsInt32 == b.IsInt32 ? a : Bottom;
    }

    public static bool Same(ConstantFact a, ConstantFact b)
    {
        return a.Kind == b.Kind
               && (a.Kind != ConstantKind.Constant || (a.Value.Equals(b.Value) && a.IsInt32 == b.IsInt32));
    }
}
