using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// The three class values that tell how a recovered record refers to a value. No Store form uses them.
/// </summary>
internal sealed class RecordClasses
{
    private const string ImmediateName = "immediate-class";

    private const string NoneName = "no-class";

    private const string AddressableName = "pointed-class";

    private const long Least = 4;

    private RecordClasses(long immediate, long none, long pointed)
    {
        Immediate = immediate;
        None = none;
        Addressable = pointed;
    }

    public static RecordClasses Fixed { get; } = new(
        RecoveredOperations.ImmediateClass, RecoveredOperations.NoClass, RecoveredOperations.AddressableClass);

    /// <summary>Gets the class meaning that the number beside it is the value itself.</summary>
    public long Immediate { get; }

    /// <summary>Gets the class of no location. An operation that defines no value returns it.</summary>
    public long None { get; }

    /// <summary>
    /// Gets the class meaning that the number beside it is a position the running activation points into.
    /// </summary>
    public long Addressable { get; }

    public HostPlacement Absent => new(None, 0);

    public static RecordClasses Choose(WordStream words)
    {
        var span = (1L << ProgramNeeds.ClassBits) - Least;
        var pool = new long[span];
        for (var at = 0; at < span; at++) pool[at] = Least + at;

        for (var at = 0; at < 3; at++)
        {
            var picked = at + (int)(words.Next() % (ulong)(span - at));
            (pool[at], pool[picked]) = (pool[picked], pool[at]);
        }

        return new RecordClasses(pool[0], pool[1], pool[2]);
    }

    public static RecordClasses Of(FormParameters parameters)
    {
        return parameters.Numbers.ContainsKey(ImmediateName)
            ? new RecordClasses(
                parameters.Number(ImmediateName), parameters.Number(NoneName), parameters.Number(AddressableName))
            : Fixed;
    }

    public FormParameters Record(FormParameters parameters)
    {
        return parameters
            .WithNumber(ImmediateName, Immediate)
            .WithNumber(NoneName, None)
            .WithNumber(AddressableName, Addressable);
    }
}
