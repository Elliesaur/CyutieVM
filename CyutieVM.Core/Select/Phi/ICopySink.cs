namespace CyutieVM.Core.Select.Phi;

/// <summary>Writes the copy steps that <see cref="ParallelCopies.Emit{TLoc}" /> orders.</summary>
internal interface ICopySink<TLoc>
{
    void Copy(TLoc dst, TLoc src);

    TLoc Temp(int slot, TLoc like);

    Exception Refusal(string message);
}
