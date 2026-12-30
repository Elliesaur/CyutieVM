using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Requirements;

internal sealed class ProgramNeeds
{
    /// <summary>The fewest operands one record of an encoded program holds.</summary>
    public const int LeastOperands = 3;

    /// <summary>The locations one record reserves beside its values under every Activation form.</summary>
    public const int RecordReserves = 128;

    /// <summary>The number of bits of a shape value that identify the class of one value.</summary>
    public const int ClassBits = 4;

    public const int ClassIndexBits = 4;

    public const int ClassesPerWord = 1 << ClassIndexBits;

    /// <summary>The number of low bits of a result word that hold the position. The class is above them.</summary>
    public const int ResultPositionBits = 56;

    private readonly int[] _locations;

    private ProgramNeeds(
        int blocks, int operations, int stated, int operands, int resumed, int receivers, int[] locations)
    {
        Blocks = blocks;
        Operations = operations;
        OperationCount = stated;
        Operands = operands;
        Resumed = resumed;
        Receivers = receivers;
        _locations = locations;
    }

    public static ProgramNeeds Nothing { get; } = new(0, 0, 0, LeastOperands, 0, 0, Classed());

    /// <summary>Gets the highest block count of any program.</summary>
    public int Blocks { get; }

    public int Operations { get; }

    public int OperationCount { get; }

    /// <summary>Gets the number of operands in one record. It is what the widest operation reads.</summary>
    public int Operands { get; }

    /// <summary>Gets the highest count of inputs and activation values in a suspending program.</summary>
    public int Resumed { get; }

    public int Receivers { get; }

    /// <summary>Gets the highest number of inputs a program receives or an invocation passes.</summary>
    public int Inputs { get; private init; }

    public int Pending { get; private init; }

    public int Initialisers { get; private init; }

    /// <summary>Gets how deeply activations nest. A band of records must hold them all.</summary>
    public int Nested { get; private init; } = 1;

    /// <summary>Gets the number of dynamic class positions that the memory of a program or level takes.</summary>
    public long MemoryPositions { get; private init; }

    public int AddressedPositions { get; private init; }

    public int Guarded { get; private init; }

    public long Words => (long)OperationCount * RecordWordsFor(Operands);

    public static int RecordWordsFor(int operands)
    {
        return 2 + ShapeWordsFor(operands) + operands;
    }

    public static int ShapeWordsFor(int operands)
    {
        return (operands + 1 + ClassesPerWord - 1) / ClassesPerWord;
    }

    public static ProgramNeeds Scan(
        IReadOnlyList<MeaningProgram> programs,
        IReadOnlyList<PooledText> literals,
        long memory,
        int guarded = 0,
        int nested = ProgramFacts.UnboundedActivation,
        long laid = 0,
        IReadOnlyCollection<int>? sealedPrograms = null,
        int executed = 0)
    {
        var blocks = 0;
        var operations = 0;
        var stated = 0;
        var operands = LeastOperands;
        var resumed = 0;
        var receivers = 0;
        var inputs = 0;
        var owed = 0;
        var pointed = 0;
        HashSet<int> initialisers = [];
        var locations = Classed();
        var reentries = ReentriesOf(programs);
        foreach (var program in programs)
        {
            blocks = Math.Max(blocks, program.Blocks().Count);
            operations = Math.Max(operations, program.Operations.Count);
            stated += program.Operations.Count;
            receivers += program.Regions.Count + ProgramFacts.ReceivedApart(program).Count;
            inputs = Math.Max(inputs, program.Parameters.Count);
            pointed = Math.Max(pointed, program.AddressedPositions);
            if (program.IsTypeInitializer) initialisers.Add(program.Id);

            var held = Classed();
            foreach (var value in program.Stored()) held[(int)value.Lifetime]++;

            var owes = 0;
            foreach (var operation in program.Operations)
            {
                operands = Math.Max(operands, operation.Operands.Count);
                inputs = Math.Max(inputs, operation.InputCount);
                if (operation.Effect is MeaningEffect.Enter) owes++;

                // The stand-in that enters a program for the host keeps its inputs. Its inputs and values are needed as
                // if it suspended.
                if (operation.Enters is { } enters && reentries.TryGetValue(enters, out var reentry))
                    resumed = Math.Max(resumed, reentry);

                // A resumption cuts a new record. The values of the stopped activation are lost unless the suspension
                // saves them with its inputs.
                if (operation.Effect is MeaningEffect.Suspend)
                    resumed = Math.Max(
                        resumed, program.Parameters.Count + held[(int)LifetimeClass.Activation]);
            }

            owed = Math.Max(owed, owes);

            for (var at = 0; at < locations.Length; at++)
                locations[at] = Math.Max(locations[at], held[at]);
        }

        if (literals.Count > 0) locations[(int)LifetimeClass.Constant] += literals.Count;

        locations[(int)LifetimeClass.Constant] += CountLocked(programs, sealedPrograms);
        locations[(int)LifetimeClass.Constant] += executed;

        locations[(int)LifetimeClass.Dynamic] =
            (int)Math.Max(locations[(int)LifetimeClass.Dynamic], Math.Max(memory, laid));

        return new ProgramNeeds(blocks, operations, stated, operands, resumed, receivers, locations)
        {
            Inputs = inputs,
            Pending = owed,
            Initialisers = initialisers.Count,
            Guarded = guarded,
            Nested = Math.Max(1, nested),
            MemoryPositions = Math.Max(laid, memory),
            AddressedPositions = pointed
        };
    }

    /// <summary>Creates the needs from a description without reading any program.</summary>
    public static ProgramNeeds Of(
        int blocks,
        int operations,
        int operands,
        IReadOnlyDictionary<LifetimeClass, int>? locations = null,
        int stated = 0,
        int resumed = 0,
        int receivers = 0,
        int inputs = 0,
        int owed = 0,
        int initialisers = 0,
        int guarded = 0,
        int nested = 1,
        long laid = 0,
        int pointed = 0)
    {
        var held = Classed();
        if (locations is not null)
            foreach (var (lifetime, count) in locations)
                held[(int)lifetime] = count;

        return new ProgramNeeds(blocks, operations, stated, operands, resumed, receivers, held)
        {
            Inputs = inputs,
            Pending = owed,
            Initialisers = initialisers,
            Guarded = guarded,
            Nested = Math.Max(1, nested),
            MemoryPositions = laid,
            AddressedPositions = pointed
        };
    }

    public int Locations(LifetimeClass lifetime)
    {
        return _locations[(int)lifetime];
    }

    public override bool Equals(object? obj)
    {
        if (obj is not ProgramNeeds other
            || Blocks != other.Blocks
            || Operations != other.Operations
            || OperationCount != other.OperationCount
            || Operands != other.Operands
            || Resumed != other.Resumed
            || Receivers != other.Receivers
            || Inputs != other.Inputs
            || Pending != other.Pending
            || Initialisers != other.Initialisers
            || Guarded != other.Guarded
            || Nested != other.Nested
            || MemoryPositions != other.MemoryPositions
            || AddressedPositions != other.AddressedPositions)
            return false;

        for (var at = 0; at < _locations.Length; at++)
            if (_locations[at] != other._locations[at])
                return false;

        return true;
    }

    public override int GetHashCode()
    {
        var held = new HashCode();
        held.Add(Blocks);
        held.Add(Operations);
        held.Add(OperationCount);
        held.Add(Operands);
        held.Add(Resumed);
        held.Add(Receivers);
        held.Add(Inputs);
        held.Add(Pending);
        held.Add(Initialisers);
        held.Add(Guarded);
        held.Add(Nested);
        held.Add(MemoryPositions);
        held.Add(AddressedPositions);
        foreach (var count in _locations) held.Add(count);

        return held.ToHashCode();
    }

    private static int[] Classed()
    {
        return new int[Enum.GetValues<LifetimeClass>().Length];
    }

    private static int CountLocked(IReadOnlyList<MeaningProgram> programs, IReadOnlyCollection<int>? sealedPrograms)
    {
        if (sealedPrograms is null || sealedPrograms.Count == 0) return 0;

        Dictionary<int, int> widest = [];
        foreach (var program in programs)
        {
            if (!sealedPrograms.Contains(program.Id)) continue;

            widest[program.Id] = Math.Max(widest.GetValueOrDefault(program.Id), program.Numbers().Count);
        }

        return widest.Values.Sum();
    }

    private static Dictionary<int, int> ReentriesOf(IReadOnlyList<MeaningProgram> programs)
    {
        Dictionary<int, int> reentries = [];
        foreach (var program in programs)
        {
            var activation = 0;
            foreach (var value in program.Stored())
                if (value.Lifetime is LifetimeClass.Activation)
                    activation++;

            var keeps = Math.Max(1, program.Parameters.Count) + (program.Suspends ? activation : 0);
            reentries[program.Id] = Math.Max(reentries.GetValueOrDefault(program.Id), keeps);
        }

        return reentries;
    }
}
