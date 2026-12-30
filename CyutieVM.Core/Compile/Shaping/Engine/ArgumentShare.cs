using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Passes one of a body's own arguments as two shares. Neither share may be dropped.</summary>
internal static class ArgumentShare
{
    public static Parameter? StoredParameter(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return null;
        if (method.Parameters.Count == 0 || body.Instructions.Count == 0) return null;

        // The recombination adds instructions at the top of the body and would shift the extent of a handler.
        if (body.ExceptionHandlers.Count > 0) return null;

        var carried = method.Parameters[method.Parameters.Count - 1];
        if (!Splittable(carried.ParameterType)) return null;

        var instructions = body.Instructions;
        instructions.CalculateOffsets();

        foreach (var instruction in instructions)
        {
            // The recombination runs at the top. A branch back to the top would combine twice and recover another
            // value.
            foreach (var label in instruction.Labels())
                if (label.Offset == 0)
                    return null;

            // A recombination at the top does not reach every read if the body writes the argument or takes its
            // address.
            if ((instruction.IsStarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
                && ReferenceEquals(instruction.GetParameter(method.Parameters), carried))
                return null;
        }

        return carried;
    }

    /// <summary>
    ///     Determines whether a chosen value may mask the return value where no argument can carry a share.
    /// </summary>
    public static bool Masks(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return false;
        if (StoredParameter(method) is not null) return false;
        if (method.Signature is not { } signature || !Splittable(signature.ReturnType)) return false;

        // All returns are rewritten because each has to return the masked value. A jmp leaves without a return. A
        // protected region contains no return.
        var returns = 0;
        foreach (var instruction in body.Instructions)
        {
            if (instruction.OpCode.Code is CilCode.Jmp) return false;
            if (instruction.OpCode.Code is CilCode.Ret) returns++;
        }

        return returns > 0;
    }

    public static void MaskReturn(MethodDefinition method, IReadOnlyList<Parameter> shares)
    {
        if (shares.Count == 0) throw new ArgumentException("A value is masked by at least one share.", nameof(shares));
        if (method.CilMethodBody is not { } body)
            throw new InvalidOperationException("A body with no instructions has no value to return.");

        var instructions = body.Instructions;
        for (var at = instructions.Count - 1; at >= 0; at--)
        {
            if (instructions[at].OpCode.Code != CilCode.Ret) continue;

            // The return instruction is reused for the load so that branches to it stay valid. The combine goes before
            // the copy that now returns.
            instructions[at].OpCode = CilOpCodes.Ldarg;
            instructions[at].Operand = shares[0];

            var into = at + 1;
            instructions.Insert(into++, new CilInstruction(CilOpCodes.Xor));
            for (var one = 1; one < shares.Count; one++)
            {
                instructions.Insert(into++, new CilInstruction(CilOpCodes.Ldarg, shares[one]));
                instructions.Insert(into++, new CilInstruction(CilOpCodes.Xor));
            }

            instructions.Insert(into, new CilInstruction(CilOpCodes.Ret));
        }
    }

    /// <summary>
    ///     Determines whether a value of this width survives being split and combined as the caller passed it.
    /// </summary>
    public static bool Splittable(TypeSignature type)
    {
        return type.ElementType is ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
            or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8;
    }

    public static void Recombine(
        MethodDefinition method, Parameter carried, IReadOnlyList<Parameter> shares)
    {
        if (shares.Count == 0) throw new ArgumentException("An argument needs at least one share.", nameof(shares));
        if (method.CilMethodBody is not { } body)
            throw new InvalidOperationException("A body with no instructions cannot recombine an argument.");

        var instructions = body.Instructions;
        var first = instructions[0];
        var opCode = first.OpCode;
        var operand = first.Operand;

        first.OpCode = CilOpCodes.Ldarg;
        first.Operand = carried;

        var at = 1;
        foreach (var share in shares)
        {
            instructions.Insert(at++, new CilInstruction(CilOpCodes.Ldarg, share));
            instructions.Insert(at++, new CilInstruction(CilOpCodes.Xor));
        }

        instructions.Insert(at++, new CilInstruction(CilOpCodes.Starg, carried));
        instructions.Insert(at, new CilInstruction(opCode, operand));
    }
}
