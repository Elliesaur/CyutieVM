using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Maps CIL comparison opcodes onto the floating point comparisons the runtime performs and their negations.
/// </summary>
internal static class FloatComparison
{
    /// <summary>
    ///     Lowers a floating point comparison. The result is negated where the CIL opcode complements the service's
    ///     operation.
    /// </summary>
    internal static EClassId Lower(LiftCore core, (FloatOp Op, bool Negate) comparison,
        EClassId left, EClassId right)
    {
        var held = core.EmitFloatOp(comparison.Op, left, right);
        return comparison.Negate
            ? core.EmitCompare(CmpKind.Equal, false, held, core.EmitConst(Value.I64(0)))
            : held;
    }

    public static (FloatOp Op, bool Negate)? Compare(CilCode code)
    {
        return code switch
        {
            CilCode.Ceq => (FloatOp.CompareEqual, false),
            CilCode.Clt => (FloatOp.CompareLess, false),
            CilCode.Cgt => (FloatOp.CompareGreater, false),
            CilCode.Clt_Un => (FloatOp.CompareLessUnordered, false),
            CilCode.Cgt_Un => (FloatOp.CompareGreaterUnordered, false),
            _ => null
        };
    }

    public static (FloatOp Op, bool Negate)? Branch(CilCode code)
    {
        return code switch
        {
            CilCode.Blt or CilCode.Blt_S => (FloatOp.CompareLess, false),
            CilCode.Bgt or CilCode.Bgt_S => (FloatOp.CompareGreater, false),
            CilCode.Beq or CilCode.Beq_S => (FloatOp.CompareEqual, false),
            CilCode.Blt_Un or CilCode.Blt_Un_S => (FloatOp.CompareLessUnordered, false),
            CilCode.Bgt_Un or CilCode.Bgt_Un_S => (FloatOp.CompareGreaterUnordered, false),

            CilCode.Ble or CilCode.Ble_S => (FloatOp.CompareGreaterUnordered, true),
            CilCode.Bge or CilCode.Bge_S => (FloatOp.CompareLessUnordered, true),
            CilCode.Ble_Un or CilCode.Ble_Un_S => (FloatOp.CompareGreater, true),
            CilCode.Bge_Un or CilCode.Bge_Un_S => (FloatOp.CompareLess, true),
            CilCode.Bne_Un or CilCode.Bne_Un_S => (FloatOp.CompareEqual, true),
            _ => null
        };
    }
}
