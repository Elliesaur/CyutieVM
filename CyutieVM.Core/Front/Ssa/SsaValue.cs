using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>One SSA version of a local or parameter.</summary>
internal sealed class SsaValue
{
    internal SsaValue(int id, SsaVariable variable, Block defBlock, SsaDefKind kind)
    {
        Id = id;
        Variable = variable;
        DefBlock = defBlock;
        Kind = kind;
    }

    public int Id { get; }

    public SsaVariable Variable { get; }

    public Block DefBlock { get; private set; }

    public SsaDefKind Kind { get; private set; }

    public bool IsPhi => Kind is SsaDefKind.Phi;

    public bool IsEntry => Kind is SsaDefKind.Entry;

    public override string ToString()
    {
        return
            $"{Variable.Name}#{Id}{Kind switch { SsaDefKind.Phi => "(phi)", SsaDefKind.Entry => "(entry)", _ => "" }}";
    }

    internal void Redefine(Block block, SsaDefKind kind)
    {
        DefBlock = block;
        Kind = kind;
    }
}
