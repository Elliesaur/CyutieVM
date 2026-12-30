using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Stores the instructions that a body keeps whole.</summary>
internal sealed class InstructionTable
{
    private readonly List<CilInstruction> _instructions = [];
    private readonly List<TypeSignature?> _resultTypes = [];

    public int Add(CilInstruction instruction, TypeSignature? resultType = null)
    {
        _instructions.Add(instruction);
        _resultTypes.Add(resultType);

        return _instructions.Count - 1;
    }

    /// <summary>Gets what the instruction at an index leaves on the stack.</summary>
    public TypeSignature? GetResult(int index)
    {
        if (index < 0 || index >= _resultTypes.Count)
            throw new ArgumentOutOfRangeException(nameof(index),
                $"A node refers to instruction {index} but the table contains only {_resultTypes.Count}.");

        return _resultTypes[index];
    }

    public CilInstruction Instruction(int index)
    {
        if (index < 0 || index >= _instructions.Count)
            throw new ArgumentOutOfRangeException(nameof(index),
                $"A node refers to instruction {index} but the table contains only {_instructions.Count}.");

        return _instructions[index];
    }
}
