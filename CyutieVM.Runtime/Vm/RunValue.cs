namespace CyutieVM.Core.Vm;

/// <summary>The random value of a run. This compiler lowers the call to a read of the engine's own.</summary>
public static class RunValue
{
    /// <summary>Returns the same value every time within one run and another one in the next run.</summary>
    /// <returns>The value of the run.</returns>
    public static long Read()
    {
        return 1;
    }
}
