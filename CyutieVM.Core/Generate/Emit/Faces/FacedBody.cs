using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>Reads the body of a routine that can share its place with another one.</summary>
internal sealed class FacedBody
{
    private readonly Dictionary<CilInstruction, int> _blockAt;

    private FacedBody(
        MethodDefinition method,
        long number,
        IReadOnlyList<FacedBlock> blocks,
        Dictionary<CilInstruction, int> blockAt)
    {
        Method = method;
        Number = number;
        Blocks = blocks;
        Handlers = [.. method.CilMethodBody!.ExceptionHandlers];
        _blockAt = blockAt;
        Shapes = blocks.SelectMany(block => block.Statements)
            .GroupBy(statement => statement.Shape).ToDictionary(group => group.Key, group => group.Count());
    }

    public MethodDefinition Method { get; }

    /// <summary>Gets the number the routine is called with.</summary>
    public long Number { get; }

    public IReadOnlyList<FacedBlock> Blocks { get; }

    public IReadOnlyList<CilExceptionHandler> Handlers { get; }

    /// <summary>Gets how many statements there are of each shape.</summary>
    public IReadOnlyDictionary<string, int> Shapes { get; }

    /// <summary>
    ///     Reads a body. Returns <c>null</c> if it begins in a protected part or keeps a value on the stack between two
    ///     blocks.
    /// </summary>
    public static FacedBody? Read(MethodDefinition method, long number)
    {
        if (method.CilMethodBody is not { Instructions.Count: > 0 } body) return null;

        var code = body.Instructions;
        code.ExpandMacros();
        code.CalculateOffsets();
        if (LeadersOf(body) is not { } leaders) return null;

        // The runtime puts the fault on the stack of a filter and of what catches it.
        HashSet<int> taking =
        [
            .. body.ExceptionHandlers.Where(one => one.FilterStart is not null).Select(one => one.FilterStart!.Offset),
            .. body.ExceptionHandlers
                .Where(one => one.HandlerType is CilExceptionHandlerType.Exception or CilExceptionHandlerType.Filter)
                .Select(one => one.HandlerStart!.Offset)
        ];

        List<(List<CilInstruction> Code, bool Continues)> cut = [];
        foreach (var instruction in code)
        {
            if (cut.Count == 0 || leaders.Contains(instruction.Offset)) cut.Add(([], true));

            cut[^1].Code.Add(instruction);
            cut[^1] = (cut[^1].Code, CanContinue(instruction));
        }

        NameValues(body, [.. cut.Select(one => one.Code)]);
        List<FacedBlock> blocks = [];
        Dictionary<CilInstruction, int> blockAt = new(ReferenceEqualityComparer.Instance);
        foreach (var (instructions, continues) in cut)
        {
            var start = instructions[0].Offset;
            if (StatementsOf(instructions, taking.Contains(start) ? 1 : 0, body) is not { } statements) return null;

            blockAt[instructions[0]] = blocks.Count;
            blocks.Add(new FacedBlock(
                statements, continues, body.ExceptionHandlers.Any(one => IsInside(one, start))));
        }

        return blocks[0].IsProtected ? null : new FacedBody(method, number, blocks, blockAt);
    }

    /// <summary>Returns the number of the block that begins at a label.</summary>
    public int BlockOf(ICilLabel label)
    {
        return _blockAt[((CilInstructionLabel)label).Instruction!];
    }

    /// <summary>Returns the number of the last block before a label. The label may be the end of the body.</summary>
    public int BlockBefore(ICilLabel label)
    {
        return label is CilInstructionLabel { Instruction: { } instruction }
               && _blockAt.TryGetValue(instruction, out var block)
            ? block - 1
            : Blocks.Count - 1;
    }

    /// <summary>Determines whether an instruction can go on with another one than the next.</summary>
    public static bool Leaves(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl is not (CilFlowControl.Next or CilFlowControl.Call
            or CilFlowControl.Meta);
    }

    private static bool CanContinue(CilInstruction last)
    {
        return last.OpCode.FlowControl is not (CilFlowControl.Branch or CilFlowControl.Return or CilFlowControl.Throw);
    }

    private static HashSet<int>? LeadersOf(CilMethodBody body)
    {
        var code = body.Instructions;
        HashSet<int> leaders = [];
        for (var at = 0; at < code.Count; at++)
        {
            if (code[at].Operand is IReadOnlyList<ICilLabel>) return null;
            if (code[at].Operand is ICilLabel label) leaders.Add(label.Offset);
            if (Leaves(code[at]) && at + 1 < code.Count) leaders.Add(code[at + 1].Offset);
        }

        foreach (var handler in body.ExceptionHandlers)
        foreach (var label in new[]
                 {
                     handler.TryStart, handler.TryEnd, handler.FilterStart, handler.HandlerStart, handler.HandlerEnd
                 })
            if (label is not null)
                leaders.Add(label.Offset);

        return leaders;
    }

    private static bool IsInside(CilExceptionHandler handler, int offset)
    {
        var handles = (handler.FilterStart ?? handler.HandlerStart)!;

        return (offset >= handler.TryStart!.Offset && offset < handler.TryEnd!.Offset)
               || (offset >= handles.Offset && offset < handler.HandlerEnd!.Offset);
    }

    private static List<FacedStatement>? StatementsOf(
        IReadOnlyList<CilInstruction> instructions, int depth, CilMethodBody body)
    {
        List<FacedStatement> statements = [];
        List<CilInstruction> statement = [];
        foreach (var instruction in instructions)
        {
            statement.Add(instruction);
            if (instruction.OpCode.FlowControl is CilFlowControl.Return or CilFlowControl.Throw
                || instruction.OpCode.Code is CilCode.Leave)
                depth = 0;
            else
                depth += instruction.GetStackPushCount() - instruction.GetStackPopCount(body);

            if (depth < 0) return null;
            if (depth > 0) continue;

            statements.Add(new FacedStatement(statement));
            statement = [];
        }

        return statement.Count == 0 ? statements : null;
    }

    // A local that only one block uses gets a new name for every value. Values that share a name could not change
    // places.
    private static void NameValues(CilMethodBody body, IReadOnlyList<IReadOnlyList<CilInstruction>> blocks)
    {
        Dictionary<CilLocalVariable, int> usedIn = new(ReferenceEqualityComparer.Instance);
        HashSet<CilLocalVariable> kept = new(ReferenceEqualityComparer.Instance);
        for (var block = 0; block < blocks.Count; block++)
            foreach (var instruction in blocks[block])
            {
                if (instruction.Operand is not CilLocalVariable local) continue;

                var isFirst = usedIn.TryAdd(local, block);
                if (instruction.OpCode.Code is not (CilCode.Ldloc or CilCode.Stloc)
                    || usedIn[local] != block
                    || (isFirst && instruction.OpCode.Code is CilCode.Ldloc))
                    kept.Add(local);
            }

        Dictionary<CilLocalVariable, CilLocalVariable> named = new(ReferenceEqualityComparer.Instance);
        foreach (var instruction in blocks.SelectMany(block => block))
        {
            if (instruction.Operand is not CilLocalVariable local || kept.Contains(local)) continue;

            if (instruction.OpCode.Code is CilCode.Stloc)
            {
                named[local] = new CilLocalVariable(local.VariableType);
                body.LocalVariables.Add(named[local]);
            }

            instruction.Operand = named[local];
        }
    }
}
