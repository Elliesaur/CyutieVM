using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>A phi that Echo omits for a loop-carried local at a control-flow join.</summary>
internal sealed class SsaPhi
{
    internal SsaPhi(
        SsaVariable variable,
        Block header,
        SsaValue result,
        IReadOnlyList<(Block Pred, SsaValue Incoming)> sources)
    {
        Variable = variable;
        Header = header;
        Result = result;
        Sources = sources;
    }

    public SsaVariable Variable { get; }

    public Block Header { get; }

    public SsaValue Result { get; }

    /// <summary>Gets one predecessor block and incoming value per predecessor of <see cref="Header" />.</summary>
    public IReadOnlyList<(Block Pred, SsaValue Incoming)> Sources { get; private set; }

    public SsaValue IncomingFrom(Block pred)
    {
        SsaValue? found = null;
        foreach (var (source, incoming) in Sources)
        {
            if (!ReferenceEquals(source, pred))
                continue;
            if (found is not null)
                throw new InvalidOperationException(
                    $"{Result} at {Header} names two incoming sources from predecessor {pred}.");

            found = incoming;
        }

        return found ?? throw new InvalidOperationException(
            $"{Result} at {Header} has no incoming source from predecessor {pred}: "
            + "pred/succ is not a real edge feeding this phi.");
    }

    /// <summary>Drops the sources whose edge is gone and returns whether there were any.</summary>
    internal bool KeepSources(Func<Block, bool> hasEdge)
    {
        var kept = Sources.Where(source => hasEdge(source.Pred)).ToList();
        if (kept.Count == Sources.Count) return false;

        Sources = kept;

        return true;
    }

    internal void Redirect(Block from, Block to)
    {
        Sources = [.. Sources.Select(source => ReferenceEquals(source.Pred, from) ? (to, source.Incoming) : source)];
    }

    public bool NamesPredecessor(Block pred)
    {
        foreach (var (source, _) in Sources)
            if (ReferenceEquals(source, pred))
                return true;

        return false;
    }
}
