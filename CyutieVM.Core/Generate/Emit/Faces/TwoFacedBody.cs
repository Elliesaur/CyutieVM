using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>
///     Lays two bodies over each other. A bit of the number the routine is called with says which one runs. What both
///     do alike is written once. Where they differ in a number both numbers are there and the bit picks one.
/// </summary>
internal sealed class TwoFacedBody
{
    /// <summary>The body whose number has the deciding bit.</summary>
    private const int Front = 0;

    private const int Back = 1;

    private readonly FacedBody[] _faces;
    private readonly CilMethodBody _body;
    private readonly FacedLocals _locals;
    private readonly CilLocalVariable _mask;
    private readonly CilLocalVariable[] _words;
    private readonly CilInstructionLabel[][] _starts;
    private readonly CilInstructionLabel[][] _ends;
    private readonly int[][] _places;
    private readonly Dictionary<(int Face, int Block, int First), CilInstructionLabel> _rests = [];

    private TwoFacedBody(FacedBody front, FacedBody back, CilMethodBody body)
    {
        _faces = [front, back];
        _body = body;
        _locals = new FacedLocals(body);
        _mask = new CilLocalVariable(front.Method.DeclaringModule!.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(_mask);
        _words = [new CilLocalVariable(_mask.VariableType), new CilLocalVariable(_mask.VariableType)];
        foreach (var word in _words) body.LocalVariables.Add(word);

        _starts = [.. _faces.Select(LabelsOf)];
        _ends = [.. _faces.Select(LabelsOf)];
        _places = [.. _faces.Select(face => new int[face.Blocks.Count])];
    }

    private CilInstructionCollection Code => _body.Instructions;

    /// <summary>Writes both bodies into the routine of the first one.</summary>
    public static void Write(FacedBody first, FacedBody second, int bit)
    {
        var isFront = (first.Number >> bit & 1) != 0;
        var body = new CilMethodBody { InitializeLocals = true };
        var faces = new TwoFacedBody(isFront ? first : second, isFront ? second : first, body);
        first.Method.CilMethodBody = body;
        faces.WriteMask(first.Method.Parameters[0], bit);
        faces.WriteBlocks();
        faces.WriteHandlers();
        body.Instructions.OptimizeMacros();
    }

    private static CilInstructionLabel[] LabelsOf(FacedBody face)
    {
        return [.. face.Blocks.Select(_ => new CilInstructionLabel())];
    }

    // All bits of the mask are set for the front and none for the back.
    private void WriteMask(Parameter number, int bit)
    {
        Code.Add(CilOpCodes.Ldarg, number);
        Code.Add(CilOpCodes.Ldc_I4, bit);
        Code.Add(CilOpCodes.Shr_Un);
        Code.Add(CilOpCodes.Ldc_I4_1);
        Code.Add(CilOpCodes.Conv_I8);
        Code.Add(CilOpCodes.And);
        Code.Add(CilOpCodes.Neg);
        Code.Add(CilOpCodes.Stloc, _mask);
    }

    // Blocks outside a protected part meet in their order. A protected part stays whole.
    private void WriteBlocks()
    {
        var met = FacedPiece.Meet(_faces[Front], _faces[Back]);
        for (var face = Front; face <= Back; face++)
        for (var at = 0; at < _places[face].Length; at++)
            _places[face][at] = -1 - face - (2 * at);

        for (var place = 0; place < met.Count; place++)
        {
            if (met[place].Front is { First: 0 } front) _places[Front][front.Block] = place;
            if (met[place].Back is { First: 0 } back) _places[Back][back.Block] = place;
        }

        foreach (var (front, back) in met)
            if (front is not null && back is not null) WritePair(front, back);
            else if (front is not null) WriteAlone(Front, front);
            else WriteAlone(Back, back!);

        for (var face = Front; face <= Back; face++)
        for (var at = 0; at < _faces[face].Blocks.Count; at++)
        {
            if (!_faces[face].Blocks[at].IsProtected) continue;

            WriteAlone(face, new FacedPiece(at, 0, _faces[face].Blocks[at].Statements.Count));

            // What ends a filter has to be right in front of its handler. Nothing goes on behind the last part but the
            // runtime wants an end there.
            if (at + 1 < _faces[face].Blocks.Count && _faces[face].Blocks[at + 1].IsProtected)
            {
                _ends[face][at] = _starts[face][at + 1];

                continue;
            }

            _ends[face][at].Instruction = Code.Add(CilOpCodes.Ldnull);
            Code.Add(CilOpCodes.Throw);
        }
    }

    private void WriteAlone(int face, FacedPiece piece)
    {
        var start = Code.Count;
        foreach (var statement in StatementsOf(face, piece)) WriteAlone(face, statement);

        WriteEnd(face, piece);
        if (Code.Count == start) Code.Add(CilOpCodes.Nop);

        Land(face, piece, Code[start]);
    }

    private void WritePair(FacedPiece front, FacedPiece back)
    {
        var start = Code.Count;
        WriteStatements([.. StatementsOf(Front, front)], [.. StatementsOf(Back, back)]);
        WriteEnds(front, back);
        Land(Front, front, Code[start]);
        Land(Back, back, Code[start]);
    }

    private IEnumerable<FacedStatement> StatementsOf(int face, FacedPiece piece)
    {
        return _faces[face].Blocks[piece.Block].Statements.Skip(piece.First).Take(piece.Length);
    }

    private void Land(int face, FacedPiece piece, CilInstruction start)
    {
        StartOf(face, piece).Instruction = start;
    }

    /// <summary>Returns the label of a piece. The first piece of a block has the label of the block.</summary>
    private CilInstructionLabel StartOf(int face, FacedPiece piece)
    {
        if (piece.First == 0) return _starts[face][piece.Block];

        if (!_rests.TryGetValue((face, piece.Block, piece.First), out var label))
            _rests[(face, piece.Block, piece.First)] = label = new CilInstructionLabel();

        return label;
    }

    /// <summary>Returns what follows a piece. <c>null</c> means it is left by its last statement only.</summary>
    private CilInstructionLabel? After(int face, FacedPiece piece)
    {
        var block = _faces[face].Blocks[piece.Block];
        if (piece.Past < block.Statements.Count) return StartOf(face, piece with { First = piece.Past });

        return block.Continues ? _starts[face][piece.Block + 1] : null;
    }

    /// <summary>Returns the statement that leaves the block of a piece if the piece is its last one.</summary>
    private FacedStatement? EndOf(int face, FacedPiece piece)
    {
        var block = _faces[face].Blocks[piece.Block];

        return piece.Past == block.Statements.Count ? block.Ends : null;
    }

    private void WriteStatements(IReadOnlyList<FacedStatement> front, IReadOnlyList<FacedStatement> back)
    {
        List<FacedStatement> onlyFront = [];
        List<FacedStatement> onlyBack = [];
        foreach (var (first, second) in FacedSchedule.Of(front, back))
        {
            if (first is not null && second is not null && ShareLocals(first, second))
            {
                WriteApart(onlyFront, onlyBack);
                if (first.Shape == second.Shape) WriteShared(first, second);
                else WriteBoth(first, second);

                continue;
            }

            if (first is not null) onlyFront.Add(first);
            if (second is not null) onlyBack.Add(second);
        }

        WriteApart(onlyFront, onlyBack);
    }

    private void WriteEnds(FacedPiece front, FacedPiece back)
    {
        var (one, other) = (EndOf(Front, front), EndOf(Back, back));
        if (one is not null && other is not null
            && one.Shape == other.Shape
            && GoesTo(Front, one) == GoesTo(Back, other)
            && ShareLocals(one, other))
        {
            WriteShared(one, other);
            (one, other) = (null, null);
        }

        var (first, second) = (After(Front, front), After(Back, back));
        if (one is null && other is null && first is null && second is null) return;

        var turned = new CilInstructionLabel();
        Code.Add(CilOpCodes.Ldloc, _mask);
        Code.Add(CilOpCodes.Brfalse, turned);
        WriteEnd(Front, one, first);
        turned.Instruction = Code.Add(CilOpCodes.Nop);
        WriteEnd(Back, other, second);
    }

    private void WriteEnd(int face, FacedPiece piece)
    {
        WriteEnd(face, EndOf(face, piece), After(face, piece));
    }

    private void WriteEnd(int face, FacedStatement? ends, CilInstructionLabel? after)
    {
        if (ends is not null) WriteAlone(face, ends);
        if (after is not null) Code.Add(CilOpCodes.Br, after);
    }

    private int GoesTo(int face, FacedStatement? ends)
    {
        return ends?.Last.Operand is ICilLabel label ? _places[face][_faces[face].BlockOf(label)] : int.MinValue;
    }

    private void WriteHandlers()
    {
        for (var face = Front; face <= Back; face++)
        foreach (var handler in _faces[face].Handlers)
            _body.ExceptionHandlers.Add(new CilExceptionHandler
            {
                HandlerType = handler.HandlerType,
                ExceptionType = handler.ExceptionType,
                TryStart = StartOf(face, handler.TryStart!),
                TryEnd = EndOf(face, handler.TryEnd!),
                FilterStart = handler.FilterStart is { } filter ? StartOf(face, filter) : null,
                HandlerStart = StartOf(face, handler.HandlerStart!),
                HandlerEnd = EndOf(face, handler.HandlerEnd!)
            });
    }

    private CilInstructionLabel StartOf(int face, ICilLabel label)
    {
        return _starts[face][_faces[face].BlockOf(label)];
    }

    private CilInstructionLabel EndOf(int face, ICilLabel label)
    {
        return _ends[face][_faces[face].BlockBefore(label)];
    }

    private void WriteApart(List<FacedStatement> front, List<FacedStatement> back)
    {
        if (front.Count + back.Count == 0) return;

        var turned = new CilInstructionLabel();
        var joined = new CilInstructionLabel();
        Code.Add(CilOpCodes.Ldloc, _mask);
        Code.Add(front.Count > 0 ? CilOpCodes.Brfalse : CilOpCodes.Brtrue, front.Count > 0 ? turned : joined);
        foreach (var statement in front) WriteAlone(Front, statement);

        if (front.Count > 0)
        {
            if (back.Count > 0) Code.Add(CilOpCodes.Br, joined);

            turned.Instruction = Code.Add(CilOpCodes.Nop);
        }

        foreach (var statement in back) WriteAlone(Back, statement);

        joined.Instruction = Code.Add(CilOpCodes.Nop);
        front.Clear();
        back.Clear();
    }

    private void WriteAlone(int face, FacedStatement statement)
    {
        foreach (var instruction in statement.Instructions) Code.Add(Moved(face, instruction));
    }

    private void WriteShared(FacedStatement front, FacedStatement back)
    {
        foreach (var (first, second) in front.Instructions.Zip(back.Instructions))
        {
            if (FacedStatement.LoadsWord(first))
            {
                WriteLoad(
                    _locals.Of(Front, (CilLocalVariable)first.Operand!),
                    _locals.Of(Back, (CilLocalVariable)second.Operand!));

                continue;
            }

            Code.Add(Moved(Front, first));
            if (FacedStatement.IsNumber(first) && !Equals(first.Operand, second.Operand))
                AddChoice(second, first.OpCode.Code is CilCode.Ldc_I4);
        }
    }

    // Does both operations on the words the mask chooses and keeps one of the results.
    private void WriteBoth(FacedStatement front, FacedStatement back)
    {
        for (var word = 0; word < _words.Length; word++)
        {
            Code.Add(Moved(Front, front.Instructions[word]));
            AddChoice(Moved(Back, back.Instructions[word]), false);
            Code.Add(CilOpCodes.Stloc, _words[word]);
        }

        AddOperation(front);
        AddOperation(back);
        Code.Add(CilOpCodes.Stloc, _words[0]);
        Code.Add(CilOpCodes.Ldloc, _words[0]);
        Code.Add(CilOpCodes.Xor);
        Code.Add(CilOpCodes.Ldloc, _mask);
        Code.Add(CilOpCodes.And);
        Code.Add(CilOpCodes.Ldloc, _words[0]);
        Code.Add(CilOpCodes.Xor);
        Code.Add(Moved(Front, front.Last));
    }

    private void AddOperation(FacedStatement statement)
    {
        foreach (var word in _words) Code.Add(CilOpCodes.Ldloc, word);

        if (statement.Shifts) Code.Add(CilOpCodes.Conv_I4);

        Code.Add(statement.Operation);
    }

    private void WriteLoad(CilLocalVariable front, CilLocalVariable back)
    {
        Code.Add(CilOpCodes.Ldloc, front);
        if (front == back) return;

        Code.Add(CilOpCodes.Ldloc, back);
        Code.Add(CilOpCodes.Xor);
        Code.Add(CilOpCodes.Ldloc, _mask);
        Code.Add(CilOpCodes.And);
        Code.Add(CilOpCodes.Ldloc, back);
        Code.Add(CilOpCodes.Xor);
    }

    // Both numbers stay instructions of their own because later passes hide each of them.
    private void AddChoice(CilInstruction other, bool isShort)
    {
        AddMask(isShort);
        Code.Add(CilOpCodes.And);
        Code.Add(other);
        AddMask(isShort);
        Code.Add(CilOpCodes.Not);
        Code.Add(CilOpCodes.And);
        Code.Add(CilOpCodes.Or);
    }

    private void AddMask(bool isShort)
    {
        Code.Add(CilOpCodes.Ldloc, _mask);
        if (isShort) Code.Add(CilOpCodes.Conv_I4);
    }

    private CilInstruction Moved(int face, CilInstruction instruction)
    {
        instruction.Operand = instruction.Operand switch
        {
            CilLocalVariable local => _locals.Of(face, local),
            Parameter parameter => _body.Owner!.Parameters[parameter.Index],
            ICilLabel label => _starts[face][_faces[face].BlockOf(label)],
            var operand => operand
        };

        return instruction;
    }

    // A word that is only read needs no place in common because the mask can choose between two.
    private bool ShareLocals(FacedStatement front, FacedStatement back)
    {
        return _locals.Share(
        [
            .. PlacesOf(front).Zip(PlacesOf(back))
        ]);
    }

    private static IEnumerable<CilLocalVariable> PlacesOf(FacedStatement statement)
    {
        return statement.Instructions.Where(instruction => !FacedStatement.LoadsWord(instruction))
            .Select(instruction => instruction.Operand).OfType<CilLocalVariable>();
    }
}
