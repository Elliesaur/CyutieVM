using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Describes how a program written in this machine's own idioms is written in a chosen set.</summary>
internal sealed class SetEncoder
{
    private static IReadOnlyList<(ulong X, ulong Y)> SampleWords { get; } =
    [
        (1UL, 2UL), (0UL, ulong.MaxValue), (ulong.MaxValue, 0UL), (0x5555555555555555UL, 3UL),
        (7UL, 0x8000000000000000UL)
    ];

    private readonly IReadOnlyDictionary<Opcode, int> _numbering;
    private readonly IReadOnlyCollection<Opcode> _paired;

    private SetEncoder(
        SetDefinition set,
        IReadOnlyDictionary<Opcode, int> numbering,
        IReadOnlyCollection<Opcode> paired,
        IReadOnlyList<FusedRun> fusedRuns)
    {
        Set = set;
        _numbering = numbering;
        _paired = paired;
        FusedRuns = fusedRuns;
    }

    public SetDefinition Set { get; }

    /// <summary>Gets the runs this set provides as single operations in order of decreasing length.</summary>
    public IReadOnlyList<FusedRun> FusedRuns { get; }

    /// <summary>Returns why a set cannot write every idiom of the backend or <c>null</c> if it can.</summary>
    public static string? GetNotEncodableReason(SetDefinition set)
    {
        if (SetLowering.For(set) is not { } lowering)
            return "no lowering can be built over it because some operation this writer uses has no form in it at all";

        foreach (var (idiom, op) in Isa.Computes)
            if (lowering.Of(op).AsSingle() is null)
                return $"it encodes {idiom} in no single operation of its own and the one idiom resolves to none of "
                       + "them or to more than one";

        foreach (var (_, sense) in Isa.Transfers)
            if (set.Operations.All(operation => operation.TransfersOn != sense))
                return $"nothing in it is taken on {BranchSenses.NameOf(sense)} and this writer uses that as one of "
                       + "its two jumps";

        if (set.Operations.All(operation => operation.Group != OperationGroup.External))
            return "nothing in it leaves the program for the host";

        return For(set) is null
            ? "two of its operations implement one idiom and a program written in it names neither"
            : null;
    }

    public static SetEncoder? For(SetDefinition set)
    {
        if (SetLowering.For(set) is not { } lowering) return null;

        Dictionary<Opcode, int> numbering = [];
        List<Opcode> paired = [];

        foreach (var (idiom, op) in Isa.Computes)
        {
            if (lowering.Of(op).AsSingle() is not { } single) return null;

            numbering[idiom] = At(set, single.Operation);
            if (single.ReadsFirstTwice) paired.Add(idiom);
        }

        foreach (var (idiom, sense) in Isa.Transfers)
        {
            var jump = set.Operations.FirstOrDefault(operation => operation.TransfersOn == sense);
            if (jump is null) return null;

            numbering[idiom] = At(set, jump);
        }

        // These operations are optional. The backend synthesizes any that the set lacks.
        foreach (var (idiom, op) in Isa.ExtraOperations)
        {
            if (!lowering.Lowered.Contains(op)) continue;
            if (lowering.Of(op).AsSingle() is not { } spelled) continue;

            numbering[idiom] = At(set, spelled.Operation);
            if (spelled.ReadsFirstTwice) paired.Add(idiom);
        }

        // Jumps for senses this machine lacks are optional and only shorten the program.
        foreach (var (sense, idiom) in Isa.Transferable)
        {
            var carried = set.Operations.FirstOrDefault(operation => operation.TransfersOn == sense);
            if (carried is null) continue;

            numbering[idiom] = At(set, carried);
        }

        // The overwrite is found by name because no IR node lowers to it.
        if (set.Operations.FirstOrDefault(operation => operation.Name == Isa.Overwrite) is { } move)
            numbering[Isa.Overwriting] = At(set, move);

        // Fused runs are found by name. Their values are checked too because a different function under the same name
        // would miscompile every instance.
        foreach (var fusedRun in FusedRun.Vocabulary)
        {
            if (set.Operations.FirstOrDefault(operation => operation.Name == fusedRun.Name) is not { } fused)
                continue;

            foreach (var (x, y) in SampleWords)
                if (fused.Apply(x, y) != fusedRun.Apply(x, y))
                    throw new NotSupportedException(
                        $"The set contains '{fusedRun.Name}' computing {fused.Apply(x, y)} over {x} and {y} "
                        + $"where the fused run of the same name computes {fusedRun.Apply(x, y)}. One name "
                        + "meaning two functions writes every occurrence of that run as something else.");

            numbering[fusedRun.Idiom] = At(set, fused);
        }

        // Discovered runs have no declared name and are taken from the operation itself.
        foreach (var operation in set.Operations)
            if (operation.FusedRun is { } discovered && !numbering.ContainsKey(discovered.Idiom))
                numbering[discovered.Idiom] = At(set, operation);

        var hostCall = set.Operations.FirstOrDefault(
            operation => operation.Group == OperationGroup.External);
        if (hostCall is null) return null;

        numbering[Isa.HostCall] = At(set, hostCall);

        if (numbering.Values.Any(index => index < 0)) return null;

        IReadOnlyList<FusedRun> runs =
        [
            .. set.Operations
                .Select(operation => operation.FusedRun)
                .OfType<FusedRun>()
                .Where(one => numbering.ContainsKey(one.Idiom))
                .OrderByDescending(one => one.Run.Count)
                .ThenBy(one => one.Name, StringComparer.Ordinal)
        ];

        return new SetEncoder(set, numbering, paired, runs);
    }

    public bool CanEncode(Opcode idiom)
    {
        return _numbering.ContainsKey(idiom);
    }

    private static int At(SetDefinition set, OperationDefinition operation)
    {
        for (var index = 0; index < set.Operations.Count; index++)
            if (ReferenceEquals(set.Operations[index], operation))
                return index;

        return -1;
    }

    public Instruction[] Encode(IReadOnlyList<Instruction> code)
    {
        var written = new Instruction[code.Count];
        for (var at = 0; at < code.Count; at++) written[at] = Encode(code[at]);

        return written;
    }

    public Instruction Encode(Instruction instruction)
    {
        if (!_numbering.TryGetValue(instruction.Op, out var index))
            throw new NotSupportedException(
                $"The idiom {instruction.Op} is not one this encoding was built for. The backend emitted something the "
                + "chosen set never selected.");

        return Isa.Under((Opcode)index, instruction, _paired.Contains(instruction.Op));
    }
}
