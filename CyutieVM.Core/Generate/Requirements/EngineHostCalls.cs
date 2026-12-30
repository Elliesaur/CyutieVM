namespace CyutieVM.Core.Generate.Requirements;

/// <summary>The host calls an emitted engine handles itself.</summary>
internal static class EngineHostCalls
{
    public const string HeapTake = "heap-taken";

    public const string HostObjectQuery = "held-asked";

    public static bool Handles(string hostCall)
    {
        return string.Equals(hostCall, HeapTake, StringComparison.Ordinal)
               || string.Equals(hostCall, HostObjectQuery, StringComparison.Ordinal);
    }
}
