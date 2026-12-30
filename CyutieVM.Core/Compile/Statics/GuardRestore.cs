using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Statics;

internal sealed class GuardRestore
{
    private readonly List<(TypeDefinition Type, FieldDefinition Field)> _addedFields = [];
    private readonly List<(CilMethodBody Body, CilLocalVariable Local)> _addedLocals = [];
    private readonly List<(TypeDefinition Type, MethodDefinition Method)> _addedMethods = [];
    private readonly List<(CilMethodBody Body, Written[] Original)> _bodies = [];

    public IReadOnlyList<MethodDefinition> AddedHelpers => [.. _addedMethods.Select(m => m.Method)];

    public IReadOnlyList<FieldDefinition> AddedGuardFields => [.. _addedFields.Select(f => f.Field)];

    internal void TrackAddedField(TypeDefinition type, FieldDefinition field)
    {
        _addedFields.Add((type, field));
    }

    internal void TrackAddedMethod(TypeDefinition type, MethodDefinition method)
    {
        _addedMethods.Add((type, method));
    }

    internal void TrackAddedLocal(CilMethodBody body, CilLocalVariable local)
    {
        _addedLocals.Add((body, local));
    }

    internal void TrackBody(CilMethodBody body)
    {
        _bodies.Add((body, [.. body.Instructions.Select(instruction => new Written(instruction))]));
    }

    public void Restore()
    {
        foreach (var (body, original) in _bodies)
        {
            body.Instructions.Clear();
            foreach (var written in original)
            {
                written.Instruction.OpCode = written.OpCode;
                written.Instruction.Operand = written.Operand;
                body.Instructions.Add(written.Instruction);
            }

            body.Instructions.CalculateOffsets();
        }

        foreach (var (body, local) in _addedLocals)
            body.LocalVariables.Remove(local);
        foreach (var (type, method) in _addedMethods)
            type.Methods.Remove(method);
        foreach (var (type, field) in _addedFields)
            type.Fields.Remove(field);
    }

    // A guard may rewrite an instruction in place.
    private sealed class Written
    {
        public Written(CilInstruction instruction)
        {
            Instruction = instruction;
            OpCode = instruction.OpCode;
            Operand = instruction.Operand;
        }

        public CilInstruction Instruction { get; }

        public CilOpCode OpCode { get; }

        public object? Operand { get; }
    }
}
