using System.Runtime.CompilerServices;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Encodes a program as packed values that a reader decodes one record at a time.</summary>
internal sealed partial class PackedBytesProvider : IProgramForm
{
    public const string Name = "packed-bytes";

    private const string Encoding = "encoding";

    private const string HeadAndLanes = "head-and-laned-operands";

    private const string HeadShift = "head-shift";

    private const string CountShift = "count-shift";

    private const string HeadFactor = "head-factor";

    private const string HeadOffset = "head-offset";

    private const string HeadSpace = "head-space";

    private const string KindOrder = "kind-order";

    private const string LaneOrder = "lane-order";

    /// <summary>The number of operands in one record.</summary>
    public const string Operands = "operands";

    private const string RecordWords = "record-words";

    private const string ShapeWords = "shape-words";

    private const string Origin = "program-origin";

    /// <summary>
    /// The number of locations of the constant class that the programs of this build may use together.
    /// </summary>
    public const string Bound = "program-bound";

    private const string UnlaneOperandRoutine = "unlanesAnOperand";
    private const string RecoverOperationRoutine = "recoversAnOperation";
    private const string ShapeClassRoutine = "classInAShape";
    private const string OperationShapeRoutine = "shapeOfAnOperation";
    private const string OperationResultRoutine = "resultOfAnOperation";
    private const string RunBlockRoutine = "runsBlocks";

    private const string Heads = "heads";
    private const string RecoveryKey = "recovery-key";

    private const string ReachOperationRoutine = "reachesAnOperation";
    private const string OperationOperandRoutine = "operandOfAnOperation";

    private const string ProgramRoutine = "holdsAProgram";

    private const int Lanes = 8;

    private const int LaneBits = 3;

    private const long ClassMask = (1L << ProgramNeeds.ClassBits) - 1;

    private const int LaneWidth = 8;

    private const long LaneMask = 255;

    private const long Spellings = 4;

    private const long LeastBound = 4096;

    private const long BoundSpan = 4096;

    private const int LeastGroupSize = 3;

    private const int GroupSizeSpan = 8;

    private const ulong Domain = 0x50_41_43_4B_45_44_42_59UL;

    private static readonly MeaningType Word = WordMasks.Word;

    private static readonly ConditionalWeakTable<FormParameters, KindNumbering> Numberings = new();

    private static readonly long Relations = Enum.GetValues<MeaningRelation>().Length * 2;

    private static readonly IReadOnlyList<int> Widths = [1, 8, 16, 32, 64];

    public Requirement Requirement => Requirement.Program;

    public string Form => Name;

    // The constants of a program are operands of its records here and are not stored against readings of the image.
    public bool IsDrawn => false;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [RecoveredOperations.RecoversOperations];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Store, RecoveredOperations.AddressableLocations),
        new FormNeed(Requirement.Store, StoredClasses.PreRelatedLocations)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var held = Constants(chosenSoFar);

        // The record holds as many operands as the widest operation reads. The lanes move down when every program's
        // values leave too little room above them in the constant class.
        var needs = chosenSoFar.Set.Needed;
        var operands = (long)needs.Operands;
        var record = ProgramNeeds.RecordWordsFor(needs.Operands);
        var needed = needs.Words;
        var factor = words.Next() | 1UL;
        var origin = Math.Min((long)(words.Next() % Lanes), Math.Max(0, held - needed));
        var bound = Math.Min(
            Math.Max(needed, LeastBound) + (long)(words.Next() % BoundSpan), held - origin);

        if (bound < needed || bound < record)
            throw new FormCompositionException(
                $"The chosen Store form has {held} locations of the constant class. This form places every program "
                + $"from position {origin} of it and has room for {bound} values but the programs this build lifted "
                + $"need {needed}.");

        var head = (int)(words.Next() % (ulong)Lanes);
        var count = (head + 1 + (int)(words.Next() % (ulong)(Lanes - 1))) % Lanes;
        var parameters = FormParameters.None
            .WithChoice(Encoding, HeadAndLanes)
            .WithNumber(HeadShift, head * LaneWidth)
            .WithNumber(CountShift, count * LaneWidth)
            .WithNumber(HeadFactor, unchecked((long)factor))
            .WithNumber(HeadOffset, (long)(words.Next() & (ulong)LaneMask))
            .WithNumber(HeadSpace, LaneMask + 1)
            .WithNumber(LaneOrder, Drew(words))
            .WithNumber(Operands, operands)
            .WithNumber(ShapeWords, ProgramNeeds.ShapeWordsFor(needs.Operands))
            .WithNumber(RecordWords, record)
            .WithNumber(Origin, origin)
            .WithNumber(Bound, bound)
            .WithChoice(KindOrder, KindNumbering.Draw(words, (int)Kinds(), Withheld(chosenSoFar)));

        parameters = RecordClasses.Choose(words).Record(parameters);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public IReadOnlySet<MeaningEffect> Recovers(FormParameters parameters)
    {
        return RecoveredOperations.Every;
    }

    public bool NamesOperations(FormParameters parameters)
    {
        return true;
    }

    /// <summary>
    /// Writes a check that rejects a record naming a different kind from the operation at that position.
    /// </summary>
    public void WriteRecovers(
        IReadOnlyList<ApiMethod> family,
        long position,
        MeaningOp operation,
        VariantAssignment variant,
        int operationIndex,
        IEngineTarget target,
        FormParameters parameters)
    {
        if (family.Count != RecoveredOperations.PlacedFamilySize)
            throw new EmissionException(
                $"The Program form '{Name}' declares {RecoveredOperations.PlacedFamilySize} routines and the "
                + $"family passed in declares {family.Count}.");

        if (Numbering(parameters).Withholds(Kinding(operation)))
            throw new EmissionException(
                $"A program of this build uses {operation.Effect} but its operation set withholds it.");

        var read = target.Call(family[0], [target.Constant(Word, position)])
                   ?? throw new EmissionException(
                       "A recovery returns the kind of an operation and this one returned none.");

        var head = Headed(Kinded(operation, parameters), parameters, HeadsOf(variant, operationIndex));
        var returned = unchecked(head + KeyOf(variant, operationIndex));
        var stated = target.Compare(
            MeaningRelation.Equal, read, target.Constant(Word, unchecked((long)returned)));

        var past = target.Label();
        target.GoToWhen(stated, true, past);
        EngineRefusal.Raise(target, EngineRefusal.KeyBytesKindMismatch);
        target.Mark(past);
    }

    /// <summary>Returns the position where the records of one program begin.</summary>
    public long NameOf(ProgramLayout laid, int program, FormParameters parameters)
    {
        if (program < 0)
            throw new EmissionException(
                $"The Program form '{Name}' names a program by where its records begin but {program} is not a position "
                + "in the program list.");

        return laid.Before(program) * parameters.Number(RecordWords);
    }

    /// <summary>Returns the position past every record of the run.</summary>
    public long EndedAt(FormParameters parameters)
    {
        return parameters.Number(Bound) * parameters.Number(RecordWords);
    }

    public long PositionOf(
        ProgramLayout laid,
        MeaningProgram program,
        int operation,
        VariantAssignment variant,
        FormParameters parameters)
    {
        if (operation < 0 || operation >= program.Operations.Count)
            throw new EmissionException(
                $"The Program form '{Name}' counts the values of a record but {operation} is not one of the "
                + $"{program.Operations.Count} operations this program contains.");

        return NameOf(laid, program.Id, parameters) + (operation * parameters.Number(RecordWords));
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.Param] = 0,

            [ENodeOp.BlockInput] = 0,
            [ENodeOp.Effect] = 0,
            [ENodeOp.Region] = 0,
            [ENodeOp.Return] = 0,
            [ENodeOp.Const] = 1,
            [ENodeOp.Add] = 2,
            [ENodeOp.And] = 2,
            [ENodeOp.Not] = 2,
            [ENodeOp.Shl] = 2,
            [ENodeOp.Shr] = 2,
            [ENodeOp.Sub] = 5,

            // This encoding has neither. An or is De Morgan over complements and an exclusive or adds a masked
            // complement.
            [ENodeOp.Or] = 8,
            [ENodeOp.Xor] = 14,

            // The signed case adds an XOR and a bias ADD to the move and AND mask. It sets the price to avoid
            // understating the cost.
            [ENodeOp.Truncate] = 12,
            [ENodeOp.Cmp] = 5,
            [ENodeOp.SelectOnCompare] = 6,

            [ENodeOp.Select] = 19,

            // A product is a shift and add loop of 64 steps because this encoding has no multiply.
            [ENodeOp.Mul] = 24,
            [ENodeOp.Div] = 48,
            [ENodeOp.Rem] = 48,
            [ENodeOp.DivUn] = 48,
            [ENodeOp.RemUn] = 48,
            [ENodeOp.AddOvf] = 12,
            [ENodeOp.SubOvf] = 12,
            [ENodeOp.MulOvf] = 76,
            [ENodeOp.NullCheck] = 6,

            [ENodeOp.RaiseIf] = 4,
            [ENodeOp.ExceptionObject] = 1,
            [ENodeOp.ExceptionKey] = 1,
            [ENodeOp.FaultingValue] = 1,
            [ENodeOp.Call] = 1,

            [ENodeOp.MethodAddr] = 2,
            [ENodeOp.CallVirt] = 1,

            [ENodeOp.Syscall] = 3,

            [ENodeOp.CastCheck] = 5,

            [ENodeOp.BoundsCheck] = 12,

            [ENodeOp.FrameAddr] = 2,

            [ENodeOp.Stored] = 1
        };
    }

    public ApiMethod? Write(
        ProgramLayout laid,
        MeaningProgram program,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        HostWords puts,
        IOperationSink stands)
    {
        var encoded = Encoded(laid, program, variant, parameters, stands);
        var at = parameters.Number(Origin) + NameOf(laid, program.Id, parameters);
        var holds = target.DeclareRoutine(ProgramRoutine + program.Id, null, []);
        target.Begin(holds);
        puts.PutRun(target, LifetimeClass.Constant, at, [.. encoded.Select(word => unchecked((long)word))]);

        target.Return(null);
        target.End();

        Placed(laid, program, variant, target, parameters, stands);

        return holds;
    }

    private void Placed(
        ProgramLayout laid,
        MeaningProgram program,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        IOperationSink stands)
    {
        var starts = program.Blocks();
        var numbers = new long[starts.Count];
        var results = new long[starts.Count];
        for (var block = 0; block < starts.Count; block++)
        {
            numbers[block] = PositionOf(laid, program, starts[block], variant, parameters);
            results[block] = RecoveredOperations.Ends(program, starts, block) ? EndedAt(parameters) : numbers[block];
        }

        var bound = LeastGroupSize + (int)(new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0])), Domain ^ unchecked((ulong)program.Id)).Next()
            % GroupSizeSpan);

        BlockRoutines.Write(
            RunBlockRoutine,
            program,
            starts,
            BlockRoutines.Deal(program, starts, variant, bound, Name),
            numbers,
            results,
            variant,
            target,
            stands);
    }

    private IReadOnlyList<ulong> Encoded(
        ProgramLayout laid,
        MeaningProgram program,
        VariantAssignment variant,
        FormParameters parameters,
        IOperationSink stands)
    {
        var record = (int)parameters.Number(RecordWords);
        var shapes = (int)parameters.Number(ShapeWords);
        var carried = (int)parameters.Number(Operands);
        var begins = NameOf(laid, program.Id, parameters);
        var nowhere = RecordClasses.Of(parameters).Absent;
        if (begins + (program.Operations.Count * record) > parameters.Number(Bound))
            throw new EmissionException(
                $"This program begins at value {begins} of the run and has {program.Operations.Count} operations at "
                + $"{record} values each. The run was chosen too small for this build because "
                + $"{parameters.Number(Bound)} locations must contain every program.");

        List<ulong> encoded = [];
        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            if (!RecoveredOperations.Every.Contains(operation.Effect))
                throw new EmissionException(
                    $"This encoding does not recover {operation.Effect}. A reader of it would return a different "
                    + "operation from the one the compiler meant.");

            if (operation.Operands.Count > carried)
                throw new EmissionException(
                    $"An operation of {operation.Effect} reads {operation.Operands.Count} operands but one record has "
                    + $"{carried}. The record was chosen too small for this build.");

            var shape = new ulong[shapes];
            var words = new ulong[carried];
            for (var ordinal = 0; ordinal < carried; ordinal++)
            {
                var placed = ordinal < operation.Operands.Count
                    ? stands.Placement(operation.Operands[ordinal])
                    : nowhere;

                Shaped(shape, ordinal, placed.Where);
                words[ordinal] = unchecked((ulong)placed.At);
            }

            var resultPlacement = operation.Result is { } defined ? stands.Placement(defined) : nowhere;
            if (resultPlacement.At < 0 || resultPlacement.At >= 1L << ProgramNeeds.ResultPositionBits)
                throw new EmissionException(
                    $"A result is at position {resultPlacement.At} and a result value contains a position in "
                    + $"{ProgramNeeds.ResultPositionBits} bits.");

            encoded.Add(Heading(operation, parameters, HeadsOf(variant, at)));
            foreach (var word in shape) encoded.Add(Laned(word, parameters));

            foreach (var word in words) encoded.Add(Laned(word, parameters));

            encoded.Add(Laned(Resulting(resultPlacement), parameters));
        }

        return encoded;
    }

    private static ulong Resulting(HostPlacement placement)
    {
        return ((ulong)placement.Where << ProgramNeeds.ResultPositionBits) | (ulong)placement.At;
    }

    private static void Shaped(ulong[] shape, int ordinal, long where)
    {
        shape[ordinal >> ProgramNeeds.ClassIndexBits] |=
            (ulong)where << ((ordinal % ProgramNeeds.ClassesPerWord) * ProgramNeeds.ClassBits);
    }

    private static RecordDecodingInfo Decoding(FormParameters parameters)
    {
        return new RecordDecodingInfo(
            parameters.Number(HeadShift),
            parameters.Number(CountShift),
            (ulong)parameters.Number(HeadFactor),
            (ulong)parameters.Number(HeadOffset),
            (ulong)parameters.Number(HeadSpace) - 1,
            (ulong)parameters.Number(LaneOrder));
    }

    private static ulong HeadsOf(VariantAssignment variant, int operation)
    {
        return variant.WordFor(
            Requirement.Program, variant.Run.Absolute(variant.SlotOf(operation)), Heads);
    }

    private static ulong KeyOf(VariantAssignment variant, int operation)
    {
        return variant.WordFor(
            Requirement.Program, variant.Run.Absolute(variant.SlotOf(operation)), RecoveryKey);
    }

    private static ulong Moved(FormParameters parameters, ulong heads)
    {
        var decoding = Decoding(parameters);

        return unchecked(decoding.Offset + heads) & decoding.Space;
    }

    private static ulong Heading(MeaningOp operation, FormParameters parameters, ulong heads)
    {
        var decoding = Decoding(parameters);

        return (Headed(Kinded(operation, parameters), parameters, heads) << (int)decoding.Head)
               | ((ulong)operation.Operands.Count << (int)decoding.Count);
    }

    private static long Kinded(MeaningOp operation, FormParameters parameters)
    {
        var kind = Numbering(parameters).Number(Kinding(operation));
        var space = parameters.Number(HeadSpace);

        return kind < space
            ? kind
            : throw new EmissionException(
                $"This encoding names {space} kinds and {operation.Effect} has kind {kind}.");
    }

    private static long Kinding(MeaningOp operation)
    {
        var effects = Enum.GetValues<MeaningEffect>().Length;
        switch (operation.Effect)
        {
            case MeaningEffect.Compare:
                if (operation.Operands.Count != 2)
                    throw new EmissionException(
                        $"A relation reads two values and this one has {operation.Operands.Count}.");

                var relation = operation.Relation
                               ?? throw new EmissionException(
                                   "An operation compares and has no relation.");

                return effects + ((long)relation * 2)
                       + (operation.Operands[0].Type.IsSigned ? 1 : 0);
            case MeaningEffect.Convert:
                return effects + Relations + Converting(
                    operation.ConvertsTo
                    ?? throw new EmissionException(
                        "A conversion names the type it converts to and this one names none."));
            default:
                return (long)operation.Effect;
        }
    }

    private static long Converting(MeaningType resultType)
    {
        if (resultType.IsReference) return Widths.Count * Spellings;

        for (var at = 0; at < Widths.Count; at++)
            if (Widths[at] == resultType.Bits)
                return (at * Spellings) + (resultType.IsSigned ? 1 : 0) + (resultType.IsFloating ? 2 : 0);

        throw new EmissionException(
            $"This encoding names a conversion at {string.Join(", ", Widths)} bits and this one returns at "
            + $"{resultType.Bits}.");
    }

    private static long Kinds()
    {
        return Enum.GetValues<MeaningEffect>().Length + Relations + (Widths.Count * Spellings) + 1;
    }

    private static ulong Headed(long effect, FormParameters parameters, ulong heads)
    {
        var decoding = Decoding(parameters);
        if ((ulong)effect > decoding.Space)
            throw new EmissionException(
                $"This encoding names {decoding.Space + 1} effects and the one requested is numbered "
                + $"{effect}.");

        return unchecked(((ulong)effect * decoding.Factor) + Moved(parameters, heads)) & decoding.Space;
    }

    private static ulong Laned(ulong word, FormParameters parameters)
    {
        var order = Decoding(parameters).Lanes;
        var carried = 0UL;
        for (var lane = 0; lane < Lanes; lane++)
            carried |= ((word >> (lane * LaneWidth)) & (ulong)LaneMask) << (Lane(order, lane) * LaneWidth);

        return carried;
    }

    private static int Lane(ulong order, int lane)
    {
        return (int)((order >> (lane * LaneBits)) & ((1UL << LaneBits) - 1));
    }

    private static long Drew(WordStream words)
    {
        List<int> left = [];
        for (var lane = 0; lane < Lanes; lane++) left.Add(lane);

        var order = 0UL;
        for (var lane = 0; lane < Lanes; lane++)
        {
            var taken = (int)(words.Next() % (ulong)left.Count);
            order |= (ulong)left[taken] << (lane * LaneBits);
            left.RemoveAt(taken);
        }

        return unchecked((long)order);
    }

    private static KindNumbering Numbering(FormParameters parameters)
    {
        return Numberings.GetValue(parameters, one => KindNumbering.Read(one.Choice(KindOrder)));
    }

    private static IReadOnlySet<int> Withheld(FormDescription chosenSoFar)
    {
        HashSet<int> kinds = [];
        var effects = Enum.GetValues<MeaningEffect>().Length;
        foreach (var name in chosenSoFar.Envelope?.Withheld ?? [])
        {
            if (!Enum.GetNames<MeaningEffect>().Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

            var effect = Enum.Parse<MeaningEffect>(name, true);
            if (effect is MeaningEffect.Return)
                throw new FormCompositionException(
                    "Every program of this encoding ends with Return but the operation set withholds it.");

            switch (effect)
            {
                case MeaningEffect.Compare:
                    for (var kind = effects; kind < effects + Relations; kind++) kinds.Add((int)kind);

                    break;
                case MeaningEffect.Convert:
                    for (var kind = effects + Relations; kind < Kinds(); kind++) kinds.Add((int)kind);

                    break;
                default:
                    kinds.Add((int)effect);
                    break;
            }
        }

        return kinds;
    }

    private static long Constants(FormDescription chosenSoFar)
    {
        var chosen = chosenSoFar.Of(Requirement.Store);
        var store = FormCatalog.ProviderOf(chosen) as IStoreForm
                    ?? throw new FormCompositionException(
                        $"The Store form '{chosen.Form}' has no location to encode a program into.");

        // Program values go below the host objects of the strings and the cells of the key values at the top of the
        // class.
        return store.Bound(LifetimeClass.Constant, chosen.Parameters)
               - chosenSoFar.Set.Needed.Locations(LifetimeClass.Constant)
               - KeyWords.Reserved(chosenSoFar);
    }
}
