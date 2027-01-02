namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     A type test over the value an instance stores. An instance passes if the value times the factor plus the addend
///     is below the limit as an unsigned number.
/// </summary>
internal readonly record struct TypeQuestion(long Factor, long Addend, long Limit)
{
    public bool Passes(long stored)
    {
        return unchecked((ulong)(stored * Factor + Addend) < (ulong)Limit);
    }
}
