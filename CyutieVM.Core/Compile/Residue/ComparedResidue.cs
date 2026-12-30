using CyutieVM.Core.EGraph;
namespace CyutieVM.Core.Compile.Residue;

/// <summary>One comparison an artifact makes and how much of the input it depends on.</summary>
internal sealed record ComparedResidue(
    long Block, int Inputs, int Others, bool Stored, int Order, bool Widenable, bool Manufacturable,
    bool FromArgument)
{
    public bool Equality => Order == CmpKind.Equal;

    public bool Widens => Narrow && Equality && Widenable;

    public bool WidensFromMethod => Narrow && Equality && Manufacturable;

    public bool WidensFromArgument => Narrow && Equality && FromArgument;

    public bool Narrow => Inputs == 1 && !Stored;
}
