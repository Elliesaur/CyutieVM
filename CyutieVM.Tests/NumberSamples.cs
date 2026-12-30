namespace CyutieVM.Tests;

/// <summary>Arithmetic that <see cref="AntiDebugTrapTests" /> sets traps in.</summary>
public static class NumberSamples
{
    public static long Mix(long value)
    {
        return ((value * 13) + 77) ^ 0x5A5A;
    }
}
