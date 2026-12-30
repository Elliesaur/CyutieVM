namespace CyutieVM.Core.Compile.Residue;

/// <summary>One value an artifact computes and how much of the input it depends on.</summary>
internal sealed record ComputedResidue(long Block, string Op, int Inputs, bool Stored)
{
    public bool Narrow => Inputs == 1 && !Stored;
}
