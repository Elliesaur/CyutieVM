namespace CyutieVM.Core.Vm;

/// <summary>The initializer gate of one guarded type.</summary>
internal sealed class TypeInitializerGate
{
    internal const int NotStarted = 0;

    /// <summary>A caller is running it and holds the monitor.</summary>
    internal const int Running = 1;

    internal const int Finished = 2;

    internal int State { get; set; }
}
