using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Describing;

/// <summary>Writes a described derivation as instructions.</summary>
internal static class ExpressionEmission
{
    /// <summary>Emits a derivation and leaves its value on the stack.</summary>
    public static void Emit(
        CilInstructionCollection il,
        CilMethodBody body,
        TypeSignature word,
        Derivation expression,
        IReadOnlyDictionary<string, Action> inputs)
    {
        Write(il, body, word, expression, new Dictionary<string, Action>(inputs, StringComparer.Ordinal));
    }

    private static void Write(
        CilInstructionCollection il, CilMethodBody body, TypeSignature word, Derivation expression,
        Dictionary<string, Action> bound)
    {
        if (expression.IsLiteral)
        {
            il.Add(CilOpCodes.Ldc_I8, expression.Literal);

            return;
        }

        if (expression.IsBinding)
        {
            Write(il, body, word, expression.Left!, bound);
            var held = body.Declare(new CilLocalVariable(word));
            il.Add(CilOpCodes.Stloc, held);

            var shadowed = bound.TryGetValue(expression.Name!, out var earlier) ? earlier : null;
            bound[expression.Name!] = () => il.Add(CilOpCodes.Ldloc, held);
            Write(il, body, word, expression.Body!, bound);

            if (shadowed is null) bound.Remove(expression.Name!);
            else bound[expression.Name!] = shadowed;

            return;
        }

        if (expression.Name is { } named)
        {
            if (!bound.TryGetValue(named, out var push))
                throw new NotSupportedException(
                    $"The derivation reads '{named}' but nothing binds it.");

            push();

            return;
        }

        Write(il, body, word, expression.Left!, bound);
        Write(il, body, word, expression.Right!, bound);
        Compute(il, expression.Operator!.Value);
    }

    private static void Compute(CilInstructionCollection il, DerivationOperator op)
    {
        if (op is DerivationOperator.ShiftLeft or DerivationOperator.ShiftRightUnsigned)
            il.Add(CilOpCodes.Conv_I4);

        il.Add(Instruction(op));
    }

    private static CilOpCode Instruction(DerivationOperator op)
    {
        return op switch
        {
            DerivationOperator.Add => CilOpCodes.Add,
            DerivationOperator.Multiply => CilOpCodes.Mul,
            DerivationOperator.Xor => CilOpCodes.Xor,
            DerivationOperator.And => CilOpCodes.And,
            DerivationOperator.Or => CilOpCodes.Or,
            DerivationOperator.ShiftLeft => CilOpCodes.Shl,
            DerivationOperator.ShiftRightUnsigned => CilOpCodes.Shr_Un,
            _ => throw new NotSupportedException($"No instruction is described for {op}.")
        };
    }
}
