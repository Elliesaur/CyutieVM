namespace CyutieVM.Core.Generate.Lift;

internal sealed class MeaningLiftRefusal : Exception
{
    public MeaningLiftRefusal(string reason)
        : base(reason)
    {
    }
}
