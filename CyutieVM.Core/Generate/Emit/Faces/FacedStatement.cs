using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>Holds instructions that leave the stack as empty as they found it.</summary>
internal sealed class FacedStatement
{
    public FacedStatement(IReadOnlyList<CilInstruction> instructions)
    {
        Instructions = instructions;
        Shape = string.Join('|', instructions.Select(ShapeOf));
        IsPure = instructions.All(instruction => IsHarmless(instruction.OpCode.Code));
        IsWordOperation = ReadsWordOperation();
    }

    public IReadOnlyList<CilInstruction> Instructions { get; }

    /// <summary>Gets what two statements need to have in common to share their instructions.</summary>
    public string Shape { get; }

    /// <summary>Gets whether the statement only reads and writes locals and cannot fail.</summary>
    public bool IsPure { get; }

    /// <summary>
    ///     Gets whether the statement stores what one operation makes of two words. Each word is a local or a number.
    /// </summary>
    public bool IsWordOperation { get; }

    public CilInstruction Last => Instructions[^1];

    /// <summary>Gets the operation of a statement that has one.</summary>
    public CilOpCode Operation => Instructions[^2].OpCode;

    /// <summary>Gets whether the second word of the operation is a count of bits.</summary>
    public bool Shifts => Operation.Code is CilCode.Shl or CilCode.Shr_Un;

    public static bool IsNumber(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldc_I8 or CilCode.Ldc_I4;
    }

    /// <summary>Determines whether an instruction loads a local that a mask can choose.</summary>
    public static bool LoadsWord(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Ldloc, Operand: CilLocalVariable local }
               && local.VariableType.ElementType is ElementType.I8 or ElementType.U8;
    }

    private bool ReadsWordOperation()
    {
        if (Instructions.Count is not (4 or 5) || !StoresWord(Last)) return false;
        if (!IsWord(Instructions[0]) || !IsWord(Instructions[1])) return false;
        if (Instructions.Count == 5) return Shifts && Instructions[2].OpCode.Code is CilCode.Conv_I4;

        return Operation.Code is CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor;
    }

    private static bool IsWord(CilInstruction instruction)
    {
        return LoadsWord(instruction) || instruction.OpCode.Code is CilCode.Ldc_I8;
    }

    private static bool StoresWord(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Stloc, Operand: CilLocalVariable local }
               && local.VariableType.ElementType is ElementType.I8 or ElementType.U8;
    }

    private static string ShapeOf(CilInstruction instruction)
    {
        return instruction.Operand switch
        {
            _ when IsNumber(instruction) => instruction.OpCode.Code.ToString(),
            CilLocalVariable local => $"{instruction.OpCode.Code} {local.VariableType.FullName}",
            Parameter parameter => $"{instruction.OpCode.Code} {parameter.Index}",
            ICilLabel => instruction.OpCode.Code.ToString(),
            var operand => $"{instruction.OpCode.Code} {operand}"
        };
    }

    private static bool IsHarmless(CilCode code)
    {
        return code is CilCode.Nop or CilCode.Dup or CilCode.Pop or CilCode.Ldloc or CilCode.Stloc or CilCode.Ldarg
            or CilCode.Ldc_I4 or CilCode.Ldc_I8 or CilCode.Ldc_R4 or CilCode.Ldc_R8 or CilCode.Ldnull
            or CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Not
            or CilCode.Neg or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un or CilCode.Ceq or CilCode.Cgt
            or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un or CilCode.Conv_I or CilCode.Conv_I1 or CilCode.Conv_I2
            or CilCode.Conv_I4 or CilCode.Conv_I8 or CilCode.Conv_U or CilCode.Conv_U1 or CilCode.Conv_U2
            or CilCode.Conv_U4 or CilCode.Conv_U8;
    }
}
