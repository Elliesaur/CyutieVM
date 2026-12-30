using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Describes where the engine places the sign of a negative number.</summary>
internal sealed class SignRun
{
    public SignRun(long run, long characters, int most)
    {
        if (most < 1)
            throw new ArgumentOutOfRangeException(
                nameof(most), most, "A sign's run holds at least one character.");

        Run = run;
        Characters = characters;
        Most = most;
    }

    /// <summary>Gets the position that stores the number of characters in the sign.</summary>
    public long Run { get; }

    /// <summary>Gets the position the first of those characters sits at.</summary>
    public long Characters { get; }

    /// <summary>Gets the length of the run for the sign and the digit beside it together.</summary>
    public int Most { get; }

    /// <summary>Gets the position that reads the run as an array.</summary>
    public long Array => ArrayOf(Characters);

    public static long ArrayOf(long characters)
    {
        return characters - MemoryMap.ArrayElementBase;
    }
}
