using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Readiness;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
/// Offers the compile a value the engine keeps in a Store location and the value the compile expects it to have.
/// </summary>
internal sealed class KeyWords
{
    /// <summary>The number of fixed values the engine offers. Each has its own cell.</summary>
    public const int Offered = 8;

    /// <summary>The number of values the engine rewrites in pairs as it runs. Each has its own cell.</summary>
    public const int Moving = 4;

    private const string Relating = "key-words/relations/v1";

    private const string StoreRoutine = "keyWordsLaid";

    private const string MovesRoutine = "keyWordsMoved";
    private const string StoreGuard = "keyWordsLayOnce";

    private readonly MethodDefinition _recovers;
    private readonly ApiMethod _recovery;
    private readonly ApiMethod _derives;
    private readonly ulong _domain;
    private readonly MethodDefinition _reads;
    private readonly ApiMethod _access;
    private readonly ApiMethod _writes;
    private readonly bool _byClass;
    private readonly long _base;
    private readonly long[] _meant = new long[Offered + Moving];
    private readonly Correlation[] _relations = new Correlation[Moving / 2];
    private readonly WordMix[] _mixes = new WordMix[Moving / 2];
    private readonly ApiMethod?[] _relays = new ApiMethod?[Moving / 2];
    private readonly SortedSet<int> _moved = [];
    private readonly Dictionary<MethodDefinition, Dictionary<int, CilLocalVariable>> _values = [];
    private readonly Dictionary<MethodDefinition, Dictionary<int, (CilLocalVariable Multiplier, CilLocalVariable Inverse)>>
        _opened = [];
    private readonly Dictionary<MethodDefinition, HashSet<CilLocalVariable>> _filled = [];
    private readonly HashSet<CilInstruction> _opening = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _plain = [];
    private HashSet<MethodDefinition> _early = [];
    private HashSet<MethodDefinition> _known = [];
    private TypeSignature? _object;
    private string? _why;
    private ApiState? _guard;

    private KeyWords(
        MethodDefinition recovers,
        ApiMethod recovery,
        ApiMethod derives,
        MethodDefinition reads,
        ApiMethod access,
        ApiMethod writes,
        bool byClass,
        long origin,
        SeedWords believed,
        ulong domain,
        Random relating)
    {
        _recovers = recovers;
        _recovery = recovery;
        _derives = derives;
        _domain = domain;
        _reads = reads;
        _access = access;
        _writes = writes;
        _byClass = byClass;
        _base = origin;

        for (var ordinal = 0; ordinal < Offered; ordinal++)
            _meant[ordinal] = unchecked((long)believed.Of(domain, ordinal));

        for (var pair = 0; pair < _relations.Length; pair++)
        {
            var first = Offered + 2 * pair;
            _meant[first] = unchecked((long)believed.Of(domain, first));
            _relations[pair] = Correlation.Draw(relating);
            _mixes[pair] = WordMix.Draw(relating.Next(Offered), relating);
            _meant[first + 1] = unchecked((long)_relations[pair].Apply(unchecked((ulong)_meant[first])));
        }
    }

    /// <summary>Gets the routine that writes the values. <c>null</c> means the drive has not written it yet.</summary>
    public ApiMethod? Store { get; private set; }

    /// <summary>
    /// Gets the number of cells at the top of the constant class that the values take. Nothing else may use them.
    /// </summary>
    public int Cells => Offered + Moving;

    /// <summary>Gets the number of points of the walk that write a pair again.</summary>
    public int MoveCount { get; private set; }

    public bool Moves => _moved.Count > 0;

    /// <summary>Gets the number of reads of a value in the shaped bodies.</summary>
    public int Reads { get; private set; }

    /// <summary>
    /// Gets the number of numbers in the shaped bodies that are stored as the remainder against a key word.
    /// </summary>
    public int KeyConstants { get; private set; }

    /// <summary>Gets the number of numbers in the shaped bodies that are stored as a pair of literals.</summary>
    public int PlainConstants { get; private set; }

    /// <summary>Gets the number of data runs the engine copies masked by a keystream from the key values.</summary>
    public int MaskedRuns { get; private set; }

    /// <summary>Gets the number of data runs the engine copies unmasked for each reason.</summary>
    public IReadOnlyDictionary<string, int> PlainRuns => _plain;

    /// <summary>
    /// Gets whether a run written now is masked. It is not masked in a scope opened by <see cref="Plain" />.
    /// </summary>
    public bool MasksRuns => _why is null;

    /// <summary>
    /// Returns the number of cells at the top of the constant class that a description sets aside for the values.
    /// </summary>
    public static int Reserved(FormDescription description)
    {
        return Reserved(description.Set);
    }

    public static int Reserved(RequirementSet set)
    {
        return set.Needs(Requirement.Seed) && set.Needs(Requirement.Store) ? Offered + Moving : 0;
    }

    /// <summary>
    /// Opens the key words of one engine. Returns <c>null</c> if the build has nowhere to store them.
    /// </summary>
    public static KeyWords? Over(EngineBuild build, IlTarget target, ulong seed, KeySchedule keys)
    {
        if (Reserved(build.Description) == 0) return null;

        var store = build.Api(Requirement.Store);
        var access = store.EntriesFor(StoredClasses.AddressableLocations);
        // A store must publish both a read and a write because the write stores each value the run derives.
        if (access.Count < 2 || StorePorts.Behind(access[StoreRoutines.Read]) is null) return null;

        var chosen = build.Description.Of(Requirement.Store);
        if (FormCatalog.ProviderOf(chosen) is not IStoreForm form
            || form.Bound(LifetimeClass.Constant, chosen.Parameters) < 2 * (Offered + Moving))
            return null;

        var constants = StoreSite.UseHostedConstants(access, "key words");
        var byClass = constants is null;

        return new KeyWords(
            target.Expose(build.Api(Requirement.Seed).EntryFor("reaches-blake2s")),
            build.Api(Requirement.Seed).EntryFor("reaches-blake2s"),
            build.Api(Requirement.Seed).EntryFor(Stagings.DerivesWords),
            target.Expose(constants ?? StoreSite.UseHosted(access, "key words")[StoreRoutines.Read]),
            access[StoreRoutines.Read],
            access[StoreRoutines.Write],
            byClass,
            form.Bound(LifetimeClass.Constant, chosen.Parameters) - (Offered + Moving),
            SeedWords.Recovered(build.Description, seed),
            Rooted(build, seed),
            new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Relating, 4))));
    }

    private static ulong Rooted(EngineBuild build, ulong seed)
    {
        var chosen = build.Description.Of(Requirement.Seed);

        return FormCatalog.ProviderOf(chosen) is ISeedForm form
            ? form.Recovered(seed, chosen.Parameters)
            : seed;
    }

    public void WriteStore(IEngineTarget target, HostWords related)
    {
        if (target.Isolates) _guard = target.DeclareState(StoreGuard, WordMasks.Word);

        var routine = target.DeclareRoutine(StoreRoutine, null, []);
        target.Begin(routine);

        // A changed watermark byte changes every value and every site then reads something unexpected. Nothing compares
        // or faults and there is no trap for a pass to remove.
        var root = target.Call(_recovery, []);

        // Deriving through the Seed form's entry makes the run derive its keys as the compile did.
        for (var ordinal = 0; ordinal < Offered; ordinal++)
        {
            var word = target.Call(
                           _derives,
                           [
                               root ?? target.Constant(WordMasks.Word, unchecked((long)_domain)),
                               target.Constant(WordMasks.Word, ordinal)
                           ])
                       ?? throw new EmissionException(
                           "The Seed form's deriving routine returns no value and the key values cannot be derived "
                           + "from the watermark.");

            StoredClasses.Writing(
                _writes,
                word,
                MaskingSites.PlacementAt(LifetimeClass.Constant, unchecked((ulong)(_base + ordinal))),
                target);
        }

        // The pairs the engine moves are a relation over the values above. They are written as that relation defines
        // them and move with the values they derive from.
        using (Plain("the pairs that a relation over the derived values defines"))
            related.PutRun(target, LifetimeClass.Constant, _base + Offered, _meant[Offered..]);

        target.Return(null);
        target.End();
        Store = routine;
    }

    /// <summary>Copies runs plain for the given reason until the scope is disposed.</summary>
    public IDisposable Plain(string reason)
    {
        var before = _why;
        _why = reason;

        return new Restoring(this, before);
    }

    public void CountRun(bool masked)
    {
        if (masked)
        {
            MaskedRuns++;

            return;
        }

        var why = _why ?? "no reason was given";
        _plain[why] = _plain.GetValueOrDefault(why) + 1;
    }

    /// <summary>
    /// Writes the routines that write each moving pair again. The walk calls them through <see cref="Lay" />.
    /// </summary>
    public void WriteMoves(IEngineTarget target, Action<long, MeaningValue> put)
    {
        if (target.Isolates) return;

        for (var pair = 0; pair < _relays.Length; pair++)
        {
            var first = Offered + 2 * pair;
            var routine = target.DeclareRoutine(MovesRoutine + pair, null, []);
            target.Begin(routine);
            var moved = _mixes[pair].Write(target, Read(target, first), Read(target, _mixes[pair].Ordinal));
            var related = _relations[pair].Apply(target, moved);
            put(_base + first, moved);
            put(_base + first + 1, related);
            target.Return(null);
            target.End();
            _relays[pair] = routine;
        }
    }

    /// <summary>Writes a call to the routine that writes one pair again. The pairs take the points in turn.</summary>
    public void Lay(IEngineTarget target)
    {
        var pair = MoveCount % _relays.Length;
        if (_relays[pair] is not { } routine) return;

        target.Call(routine, []);
        _moved.Add(pair);
        MoveCount++;
    }

    /// <summary>
    /// Writes the call that stores the values at the entry. Isolated entries share a guard around it.
    /// </summary>
    public void WriteStoresAtEntry(IEngineTarget target)
    {
        var initializes = Store ?? throw new InvalidOperationException("No routine stores the values.");
        if (_guard is { } guard)
            target.Once(guard, initializes);
        else
            target.Call(initializes, []);
    }

    /// <summary>Determines which bodies run before the values are written or are run by the read of one.</summary>
    public void Prepare(
        IReadOnlyList<TypeDefinition> declared, IlTarget target, IReadOnlyList<MethodDefinition> readers)
    {
        var initializes = target.Expose(Store ?? throw new InvalidOperationException("No routine stores the values."));
        List<MethodDefinition> relays = [.. _relays.Where(relay => relay is not null).Select(relay => target.Expose(relay!))];
        List<MethodDefinition> first =
            [_recovers, _reads, initializes, .. relays, .. target.BlockMachinery, .. readers];

        // An entry interns its argument before it enters the engine. The table's member and any collection it starts
        // therefore run before any value is written.
        if (target.Intern is { } interns) first.Add(interns);

        HashSet<MethodDefinition> early = [.. first];
        Queue<MethodDefinition> pending = new(first);

        foreach (var method in declared.SelectMany(type => type.Methods))
        {
            if (method.IsConstructor) pending.Enqueue(method);
            if (method.CilMethodBody is not { } body) continue;
            if (!body.Instructions.Any(instruction => ReferenceEquals(instruction.Operand, _recovers))) continue;

            early.Add(method);
            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is MethodDefinition callee) pending.Enqueue(callee);
                if (ReferenceEquals(instruction.Operand, initializes)) break;
            }
        }

        while (pending.Count > 0)
        {
            var method = pending.Dequeue();
            early.Add(method);
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition callee && early.Add(callee))
                    pending.Enqueue(callee);
        }

        _early = early;
        _known = declared.SelectMany(type => type.Methods).ToHashSet();
        _object = target.HousingType ?? target.BlockObject;
        CheckMasked(declared, target, initializes);
    }

    /// <summary>
    /// Returns whether a body runs only once the values are written. Every value it reads is then the expected one.
    /// </summary>
    public bool Allows(MethodDefinition method)
    {
        // Nothing is known of when a method that was added since runs.
        return _known.Contains(method) && !_early.Contains(method)
                                       && (_object is null || FindObjectParameter(method) is not null);
    }

    public ulong Meant(int ordinal)
    {
        if (ordinal < 0 || ordinal >= Offered)
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "No such key value is offered.");

        return unchecked((ulong)_meant[ordinal]);
    }

    /// <summary>
    /// Writes a read of one value through the Store form's access and returns the value the engine holds.
    /// </summary>
    public MeaningValue Read(IEngineTarget target, int ordinal)
    {
        if (ordinal < 0 || ordinal >= Cells)
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "No such key value is offered.");

        if (target is MeaningTarget) return target.Constant(WordMasks.Word, _meant[ordinal]);

        return StoredClasses.Reading(
            _access, MaskingSites.PlacementAt(LifetimeClass.Constant, unchecked((ulong)(_base + ordinal))), target);
    }

    public KeyWord Draw(Random draw)
    {
        var ordinal = draw.Next(Offered);

        return new KeyWord(ordinal, unchecked((ulong)_meant[ordinal]));
    }

    public KeyWord Draw(int ordinal)
    {
        if (ordinal < 0 || ordinal >= Offered) throw new ArgumentOutOfRangeException(nameof(ordinal));

        return new KeyWord(ordinal, unchecked((ulong)_meant[ordinal]));
    }

    public WordPair Pair(Random draw)
    {
        if (_moved.Count == 0) throw new InvalidOperationException("No pair is written again.");

        var pair = _moved.ElementAt(draw.Next(_moved.Count));

        return new WordPair(Offered + 2 * pair, Offered + 2 * pair + 1, _relations[pair]);
    }

    public CilLocalVariable? LocalFor(MethodDefinition method, int ordinal)
    {
        return _values.TryGetValue(method, out var words) && words.TryGetValue(ordinal, out var local) ? local : null;
    }

    public IReadOnlyList<int> LoadedOrdinals(MethodDefinition method)
    {
        return _values.TryGetValue(method, out var words) ? [.. words.Keys.Where(ordinal => ordinal < Offered).Order()] : [];
    }

    /// <summary>
    /// Returns whether any round filled this local of a body with a value or with what it opened from one.
    /// </summary>
    public bool IsStored(MethodDefinition method, CilLocalVariable local)
    {
        return _filled.TryGetValue(method, out var filled) && filled.Contains(local);
    }

    /// <summary>Records the locals a body now reads its values into. Its first instructions fill them.</summary>
    public void RecordLocals(MethodDefinition method, IReadOnlyDictionary<int, CilLocalVariable> added)
    {
        if (!_values.TryGetValue(method, out var words)) _values[method] = words = [];

        foreach (var (ordinal, local) in added)
        {
            words[ordinal] = local;
            Filled(method).Add(local);
        }

        Reads += added.Count;
    }

    /// <summary>
    /// Returns the locals in which a body holds the multiplier opened from one fixed value and its inverse.
    /// </summary>
    public (CilLocalVariable Multiplier, CilLocalVariable Inverse)? MultiplierLocalsOf(MethodDefinition method, int ordinal)
    {
        return _opened.TryGetValue(method, out var opened) && opened.TryGetValue(ordinal, out var pair) ? pair : null;
    }

    /// <summary>
    /// Records the multipliers and inverses a body now opens by the ordinal of the value each is opened from.
    /// </summary>
    public void RecordMultipliers(
        MethodDefinition method,
        IReadOnlyDictionary<int, (CilLocalVariable Multiplier, CilLocalVariable Inverse, CilLocalVariable Steps)> added)
    {
        if (!_opened.TryGetValue(method, out var opened)) _opened[method] = opened = [];

        var filled = Filled(method);
        foreach (var (ordinal, (multiplier, inverse, steps)) in added)
        {
            opened[ordinal] = (multiplier, inverse);
            filled.Add(multiplier);
            filled.Add(inverse);
            filled.Add(steps);
        }
    }

    /// <summary>Counts instructions among the reads and openings a body starts with.</summary>
    public void AddToOpening(IEnumerable<CilInstruction> instructions)
    {
        foreach (var instruction in instructions) _opening.Add(instruction);
    }

    public void CountConstants(int keyed, int plain)
    {
        KeyConstants += keyed;
        PlainConstants += plain;
    }

    /// <summary>
    /// Returns whether an instruction is one of the reads or openings a body starts with. No pass keys their literals.
    /// </summary>
    public bool Opens(CilInstruction instruction)
    {
        return _opening.Contains(instruction);
    }

    /// <summary>Writes the instructions that read a value into a local at the start of a body.</summary>
    public List<CilInstruction> Read(MethodDefinition method, int ordinal, CilLocalVariable into)
    {
        var read = Load(method, ordinal);
        read.Add(new CilInstruction(CilOpCodes.Stloc, into));
        foreach (var instruction in read) _opening.Add(instruction);

        return read;
    }

    /// <summary>Writes the instructions that leave a value on the stack as the engine holds it when they run.</summary>
    public List<CilInstruction> Load(MethodDefinition method, int ordinal)
    {
        List<CilInstruction> read = [];
        if (_byClass) read.Add(new CilInstruction(CilOpCodes.Ldc_I8, StoredClasses.Ordinal(LifetimeClass.Constant)));

        read.Add(new CilInstruction(CilOpCodes.Ldc_I8, _base + ordinal));
        if (_object is not null)
            read.Add(new CilInstruction(
                CilOpCodes.Ldarg,
                FindObjectParameter(method) ?? throw new InvalidOperationException($"{method.Name} is passed no object.")));

        read.Add(new CilInstruction(CilOpCodes.Call, _reads));

        return read;
    }

    private void CheckMasked(IReadOnlyList<TypeDefinition> declared, IlTarget target, MethodDefinition initializes)
    {
        if (target.RunField is not { } table) return;

        foreach (var method in declared.SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body
                || ReferenceEquals(method, initializes)
                || !_early.Contains(method))
                continue;

            var instructions = body.Instructions;
            var laid = -1;
            for (var at = 0; at < instructions.Count; at++)
            {
                if (laid < 0 && ReferenceEquals(instructions[at].Operand, initializes)) laid = at;
                if (instructions[at].OpCode.Code is CilCode.Ldsfld && ReferenceEquals(instructions[at].Operand, table)
                    && (laid < 0 || at < laid))
                    throw new EmissionException(
                        $"{method.Name} copies a run before the key values are written and cannot unmask it.");
            }
        }
    }

    private Parameter? FindObjectParameter(MethodDefinition method)
    {
        return StateParameter.In(method, _object);
    }

    private sealed class Restoring : IDisposable
    {
        private readonly KeyWords _words;
        private readonly string? _before;

        public Restoring(KeyWords words, string? before)
        {
            _words = words;
            _before = before;
        }

        public void Dispose()
        {
            _words._why = _before;
        }
    }

    private HashSet<CilLocalVariable> Filled(MethodDefinition method)
    {
        if (!_filled.TryGetValue(method, out var filled))
            _filled[method] = filled = new HashSet<CilLocalVariable>(ReferenceEqualityComparer.Instance);

        return filled;
    }
}
