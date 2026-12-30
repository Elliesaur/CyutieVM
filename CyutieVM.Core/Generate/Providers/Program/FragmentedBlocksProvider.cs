using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// Encodes a program as one routine that takes the position and reaches each block as a chain of fragments.
/// </summary>
internal sealed partial class FragmentedBlocksProvider : IProgramForm
{
    public const string Name = "fragmented-blocks";

    /// <summary>The maximum number of fragments one block is cut into.</summary>
    public const string Pieces = "fragment-pieces";

    private const string Encoding = "encoding";

    private const string BlockFragments = "fragments-of-a-block";

    private const string EntersFragments = "entersFragments";

    private const string FragmentRoutine = "holdsAFragment";

    private const long LeastPieces = 2;

    private const long PieceSpan = 4;

    private const int MostParameters = 2;

    private const ulong Domain = 0x46_52_41_47_4D_45_4E_54UL;

    private const ulong Cutting = 0x43_55_54_42_4C_4F_43_4BUL;

    private const ulong Dispatching = 0x45_4E_54_45_52_49_4E_47UL;

    private const ulong Declaring = 0x44_45_43_4C_41_52_45_53UL;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    private static readonly MeaningType SignedWord = new(64, true, false, false);

    public Requirement Requirement => Requirement.Program;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [RecoveredOperations.RecoversOperations];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Store, RecoveredOperations.AddressableLocations)];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var parameters = PlacedBlocks.Chosen(
                FormParameters.None.WithChoice(Encoding, BlockFragments),
                words,
                chosenSoFar.Set.Needed.Blocks)
            .WithNumber(Pieces, LeastPieces + (long)(words.Next() % PieceSpan));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public IReadOnlySet<MeaningEffect> Recovers(FormParameters parameters)
    {
        return RecoveredOperations.Every;
    }

    public void WriteRecovers(
        IReadOnlyList<ApiMethod> family,
        long position,
        MeaningOp operation,
        VariantAssignment variant,
        int operationIndex,
        IEngineTarget target,
        FormParameters parameters) =>
        BlockRoutines.WriteRecovers(family, position, operation, variant, operationIndex, target, parameters);

    public long NameOf(ProgramLayout laid, int program, FormParameters parameters)
    {
        return PlacedBlocks.NameOf(program, Name);
    }

    /// <summary>Returns a value no block has. It ends a walk over a program.</summary>
    public long EndedAt(FormParameters parameters)
    {
        return PlacedBlocks.Ended(parameters);
    }

    public long PositionOf(
        ProgramLayout laid,
        MeaningProgram program,
        int operation,
        VariantAssignment variant,
        FormParameters parameters) =>
        BlockRoutines.PositionOf(laid, program, operation, variant, parameters, Name);

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return PlacedBlocks.Prices;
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
        var starts = PlacedBlocks.Cut(program, parameters, Name);
        var cut = Cut(program, starts, variant, parameters);
        var numbers = new long[starts.Count];
        for (var block = 0; block < starts.Count; block++)
            numbers[block] = PlacedBlocks.NumberOf(starts, block, variant, parameters, Name);

        var heads = PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0]));
        var entry = target.DeclareRoutine($"{EntersFragments}{program.Id}", Word, [Word]);
        var fragments = Declared(target, program.Id, cut, heads);

        WriteEntry(
            target,
            entry,
            numbers,
            starts,
            fragments,
            cut,
            new WordStream(heads, Dispatching ^ unchecked((ulong)program.Id)),
            stands);

        for (var block = 0; block < cut.Count; block++)
        for (var piece = 0; piece < cut[block].Count; piece++)
        {
            var results = RecoveredOperations.Ends(program, starts, block)
                ? PlacedBlocks.Ended(parameters)
                : numbers[block];

            WriteFragment(target, fragments[block], cut[block], piece, results, parameters, stands);
        }

        stands.RegisterPositionRoutine(numbers, entry);

        return null;
    }

    private static IReadOnlyList<IReadOnlyList<FragmentInfo>> Cut(
        MeaningProgram program, IReadOnlyList<int> starts, VariantAssignment variant, FormParameters parameters)
    {
        var bound = parameters.Number(Pieces);
        if (bound < 1)
            throw new EmissionException($"The Program form '{Name}' cuts a block into at most {bound} fragments.");

        var words = new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0])), Cutting ^ unchecked((ulong)program.Id));

        List<List<int>> begins = [];
        for (var block = 0; block < starts.Count; block++)
        {
            var past = block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count;
            begins.Add(Begun(starts[block], past, (int)Math.Min(bound, past - starts[block]), words));
        }

        CutOnce(begins, starts, program.Operations.Count, bound, words);

        List<FragmentInfo> every = [];
        List<IReadOnlyList<FragmentInfo>> cut = [];
        for (var block = 0; block < starts.Count; block++)
        {
            var past = block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count;
            List<FragmentInfo> pieces = [];
            for (var piece = 0; piece < begins[block].Count; piece++)
            {
                var fragment = Signed(
                    begins[block][piece],
                    piece + 1 < begins[block].Count ? begins[block][piece + 1] : past,
                    (int)(words.Next() % (MostParameters + 1)),
                    words);

                pieces.Add(fragment);
                every.Add(fragment);
            }

            cut.Add(pieces);
        }

        if (every.Count >= 2 && every.TrueForAll(fragment => fragment.Alike(every[0])))
        {
            var last = cut[^1];
            var moved = Signed(
                last[^1].First, last[^1].Past, (last[^1].Parameters.Count + 1) % (MostParameters + 1), words);

            cut[^1] = [.. last.Take(last.Count - 1), moved];
        }

        return cut;
    }

    private static List<int> Begun(int first, int past, int most, WordStream words)
    {
        var pieces = 1 + (int)(words.Next() % (ulong)Math.Max(1, most));
        List<int> boundaries = [];
        for (var at = first + 1; at < past; at++) boundaries.Add(at);

        List<int> begins = [first];
        for (var piece = 1; piece < pieces && boundaries.Count > 0; piece++)
        {
            var taken = (int)(words.Next() % (ulong)boundaries.Count);
            begins.Add(boundaries[taken]);
            boundaries.RemoveAt(taken);
        }

        begins.Sort();

        return begins;
    }

    private static void CutOnce(
        List<List<int>> begins, IReadOnlyList<int> starts, int operations, long bound, WordStream words)
    {
        if (bound < 2) return;

        var widest = -1;
        var width = 1;
        for (var block = 0; block < starts.Count; block++)
        {
            if (begins[block].Count > 1) return;

            var past = block + 1 < starts.Count ? starts[block + 1] : operations;
            if (past - starts[block] <= width) continue;

            widest = block;
            width = past - starts[block];
        }

        if (widest < 0) return;

        begins[widest].Add(starts[widest] + 1 + (int)(words.Next() % (ulong)(width - 1)));
    }

    private static FragmentInfo Signed(int first, int past, int count, WordStream words)
    {
        List<MeaningType> parameters = [];
        List<long> arguments = [];
        List<bool> checks = [];
        for (var at = 0; at < count; at++)
        {
            parameters.Add(words.Next() % 2 == 0 ? Word : SignedWord);
            arguments.Add(unchecked((long)words.Next()));
            checks.Add(words.Next() % 2 == 0);
        }

        return new FragmentInfo
        {
            First = first,
            Past = past,
            Parameters = parameters,
            Arguments = arguments,
            Checks = checks
        };
    }

    private static IReadOnlyList<IReadOnlyList<ApiMethod>> Declared(
        IEngineTarget target, int program, IReadOnlyList<IReadOnlyList<FragmentInfo>> cut, ulong heads)
    {
        List<(int Block, int Piece)> places = [];
        for (var block = 0; block < cut.Count; block++)
        for (var piece = 0; piece < cut[block].Count; piece++)
            places.Add((block, piece));

        var declared = new ApiMethod[cut.Count][];
        for (var block = 0; block < cut.Count; block++) declared[block] = new ApiMethod[cut[block].Count];

        foreach (var place in PlacedBlocks.BlockOrder(places.Count, new WordStream(heads, Declaring ^ unchecked((ulong)program))))
        {
            var (block, piece) = places[place];
            declared[block][piece] = target.DeclareRoutine(
                $"{FragmentRoutine}{program}_{block}_{piece}", Word, cut[block][piece].Parameters);
        }

        return declared;
    }

    private static void WriteEntry(
        IEngineTarget target,
        ApiMethod entry,
        IReadOnlyList<long> numbers,
        IReadOnlyList<int> starts,
        IReadOnlyList<IReadOnlyList<ApiMethod>> fragments,
        IReadOnlyList<IReadOnlyList<FragmentInfo>> cut,
        WordStream words,
        IOperationSink stands)
    {
        var position = target.Begin(entry)[0];
        List<(long Number, EngineLabel Lands)> arms = [];
        foreach (var number in numbers) arms.Add((number, target.Label()));

        var otherwise = target.Label();
        var pathed = stands.ReadPath(target, numbers.Select((number, block) => (number, starts[block])));
        new DispatchTree(words).Write(target, position, arms, otherwise, pathed);

        target.Mark(otherwise);
        PlacedBlocks.Refuse(target);

        foreach (var block in PlacedBlocks.BlockOrder(arms.Count, words))
        {
            target.Mark(arms[block].Lands);
            target.Return(
                target.Call(fragments[block][0], FragmentArguments(target, cut[block][0]))
                ?? throw new EmissionException("A fragment returns a block and the first of this one returned none."));
        }

        target.End();
    }

    private static void WriteFragment(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> fragments,
        IReadOnlyList<FragmentInfo> pieces,
        int piece,
        long results,
        FormParameters parameters,
        IOperationSink stands)
    {
        var fragment = pieces[piece];
        var received = target.Begin(fragments[piece]);
        EngineLabel? refused = null;
        for (var at = 0; at < fragment.Parameters.Count; at++)
        {
            if (!fragment.Checks[at]) continue;

            refused ??= target.Label();
            target.GoToWhen(
                target.Compare(
                    MeaningRelation.Equal,
                    received[at],
                    target.Constant(fragment.Parameters[at], fragment.Arguments[at])),
                false,
                refused);
        }

        if (fragment.First == 0) stands.ReadInputs();

        for (var at = fragment.First; at < fragment.Past; at++) stands.Write(at);

        target.Return(piece + 1 < pieces.Count
            ? target.Call(fragments[piece + 1], FragmentArguments(target, pieces[piece + 1]))
              ?? throw new EmissionException("A fragment returns a block and the one after it returned none.")
            : target.Constant(Word, results));

        if (refused is not null)
        {
            target.Mark(refused);
            target.Return(target.Constant(Word, PlacedBlocks.Ended(parameters)));
        }

        target.End();
    }

    private static IReadOnlyList<MeaningValue> FragmentArguments(IEngineTarget target, FragmentInfo fragment)
    {
        List<MeaningValue> passed = [];
        for (var at = 0; at < fragment.Parameters.Count; at++)
            passed.Add(target.Constant(fragment.Parameters[at], fragment.Arguments[at]));

        return passed;
    }

    private sealed class FragmentInfo
    {
        public required int First { get; init; }

        /// <summary>Gets the operation after the last one in the fragment.</summary>
        public required int Past { get; init; }

        public required IReadOnlyList<MeaningType> Parameters { get; init; }

        public required IReadOnlyList<long> Arguments { get; init; }

        /// <summary>Gets whether the fragment checks each parameter against the constant passed to it.</summary>
        public required IReadOnlyList<bool> Checks { get; init; }

        /// <summary>Determines whether another fragment is declared with the same signature as this one.</summary>
        public bool Alike(FragmentInfo other)
        {
            return Parameters.Count == other.Parameters.Count
                   && Parameters.Zip(other.Parameters).All(pair => pair.First.Equals(pair.Second));
        }
    }
}
