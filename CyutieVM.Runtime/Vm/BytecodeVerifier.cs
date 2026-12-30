namespace CyutieVM.Core.Vm;

/// <summary>Checks that a compiled instruction stream is well-formed before it is run.</summary>
public static class BytecodeVerifier
{
    /// <summary>Verifies a compiled program.</summary>
    /// <param name="code">The instruction stream.</param>
    /// <returns>One message per violation. The list is empty when the stream is well-formed.</returns>
    public static IReadOnlyList<string> Verify(IReadOnlyList<Instruction> code)
    {
        var violations = new List<string>();

        for (var i = 0; i < code.Count; i++)
        {
            var instruction = code[i];

            if (Violation(code.Count, i, instruction, instruction.Dst, "destination") is { } destination)
                violations.Add(destination);

            if (instruction.HasSrc
                && Violation(code.Count, i, instruction, instruction.Src, "source") is { } source)
                violations.Add(source);
        }

        return violations;
    }

    private static string? Violation(
        int count, int at, Instruction instruction, Operand operand, string role)
    {
        if (operand.Kind != OperandKind.Target || operand.IsIndirect) return null;

        // One past the last instruction is the normal exit.
        if (operand.Offset >= 0 && operand.Offset <= count) return null;

        return $"instruction {at} ({instruction.Op}) jumps via its {role} to address {operand.Offset} outside the "
            + $"program's 0 to {count}.";
    }
}
