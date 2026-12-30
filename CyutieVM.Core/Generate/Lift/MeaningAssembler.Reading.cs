using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Generate.Lift;

internal sealed partial class MeaningAssembler
{
    private static string Routine(string hostCall)
    {
        var member = hostCall.LastIndexOf("::", StringComparison.Ordinal);
        var named = member < 0 ? hostCall : hostCall[(member + 2)..];
        var arguments = named.IndexOf('(', StringComparison.Ordinal);
        if (arguments >= 0) named = named[..arguments];

        return named.EndsWith('>') ? named[..GenericDepth(named)] : named;
    }

    private static int GenericDepth(string named)
    {
        var depth = 0;
        for (var at = named.Length - 1; at >= 0; at--)
            switch (named[at])
            {
                case '>':
                    depth++;

                    break;
                case '<' when --depth == 0:
                    return at;
            }

        return named.Length;
    }

    private static MeaningType TypeOf(ENode node)
    {
        switch (node.Op)
        {
            case ENodeOp.Cmp:
                return MeaningType.Flag;
            case ENodeOp.Truncate:
                var (bits, signed) = TruncateAux.Unpack(node.Aux);

                return bits is 8 or 16 or 32
                    ? new MeaningType(bits, signed, false, false)
                    : throw new MeaningLiftRefusal($"A conversion to {bits} bits is not a narrow width.");
            case ENodeOp.Const:
                return node.Constant.Tag switch
                {
                    ValueTag.F64 => new MeaningType(WordBits, false, false, true),
                    ValueTag.Ref when node.Constant.RawBits() == 0 => MeaningType.Reference,
                    _ => Word
                };
            default:
                return Word;
        }
    }

    private static ENode NodeOf(LiftedStretch stretch, EClassId eclass)
    {
        if (stretch.Graph is not { } graph)
            throw new MeaningLiftRefusal("A run was taken out of no graph and its classes mean nothing.");

        var canonical = graph.Find(eclass);

        return stretch.Choices.TryGetValue(canonical, out var node)
            ? node
            : throw new MeaningLiftRefusal("A class of the run has no chosen node and means nothing.");
    }

    private static int Valued(ENode node)
    {
        return node.Op.OrderedByLastChild() && node.Children.Length > 0
            ? node.Children.Length - 1
            : node.Children.Length;
    }

    private HashSet<int> PromotedAcrossActivation(LiftedStretch stretch)
    {
        Dictionary<ENode, int> defined = [];
        for (var position = 0; position < stretch.Schedule.Count; position++)
            defined.TryAdd(stretch.Schedule[position], position);

        HashSet<int> promoted = [];
        var lastRead = new int[stretch.Schedule.Count];
        var holder = new int[stretch.Schedule.Count];
        List<int> invocations = [];
        for (var position = 0; position < stretch.Schedule.Count; position++)
        {
            var node = stretch.Schedule[position];
            holder[position] = position;
            if (FindOriginal(stretch, node) is { } restated
                && defined.TryGetValue(restated, out var minter)
                && minter < position)
                holder[position] = holder[minter];

            var collects = Collects(node);
            if (MeaningOperators.Of(node.Op).Effect is MeaningEffect.Invoke || EntersProgram(node) || collects)
                invocations.Add(position);

            foreach (var read in Reads(stretch, node))
            {
                if (!defined.TryGetValue(read, out var at)) continue;

                at = holder[at];
                lastRead[at] = Math.Max(lastRead[at], position);
                if (collects && at < position) promoted.Add(at);
            }
        }

        var ends = stretch.Schedule.Count;
        foreach (var eclass in ExitReads(stretch))
        {
            var read = NodeOf(stretch, eclass);
            if (defined.TryGetValue(read, out var at))
                lastRead[holder[at]] = ends;
        }

        foreach (var invocation in invocations)
            for (var position = 0; position < invocation; position++)
                if (lastRead[position] > invocation)
                    promoted.Add(position);

        return promoted;
    }

    private static ENode? FindOriginal(LiftedStretch stretch, ENode node)
    {
        if (MeaningOperators.Of(node.Op).Shape is not (OperatorShape.Aliases or OperatorShape.Guarded))
            return null;

        foreach (var read in Reads(stretch, node))
            if (MeaningOperators.Of(read.Op).Shape is not OperatorShape.Orders)
                return read;

        return null;
    }

    private bool EntersProgram(ENode node)
    {
        return MeaningOperators.Of(node.Op).Effect is MeaningEffect.Cross
               && HostCalls.NameOf(node.Aux) is { } named
               && MeaningOperators.CrossedAs(Routine(named)) is null
               && HostCalls.Entering(node.Aux) is not null;
    }

    private bool Collects(ENode node)
    {
        return MeaningOperators.Of(node.Op).Effect is MeaningEffect.Cross
               && HostCalls.NameOf(node.Aux) is { } named
               && MeaningOperators.CrossedAs(Routine(named)) is null
               && HostCalls.Collects(node.Aux);
    }

    private static IEnumerable<ENode> Reads(LiftedStretch stretch, ENode node)
    {
        var valued = Valued(node);
        for (var child = 0; child < valued; child++)
            yield return NodeOf(stretch, node.Children[child]);
    }

    private static IEnumerable<EClassId> ExitReads(LiftedStretch stretch)
    {
        switch (stretch.Exit)
        {
            case LiftedExit.Completes { Value: { } returned }:
                yield return returned;

                break;
            case LiftedExit.Raises { Thrown: { } thrown }:
                yield return thrown;

                break;
            case LiftedExit.Branches { Condition: ExitValue.Local branched }:
                yield return branched.Class;

                break;
            case LiftedExit.Chooses { Index: ExitValue.Local chosen }:
                yield return chosen.Class;

                break;
        }
    }
}
