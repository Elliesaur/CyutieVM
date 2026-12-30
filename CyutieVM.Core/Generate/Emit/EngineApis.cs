using System.Text;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Contains what every requirement's reader published.</summary>
internal sealed class EngineApis
{
    private readonly Dictionary<Requirement, IReadOnlyList<EngineApi>> _published;

    public EngineApis(
        FormDescription description,
        SlotRun run,
        VariantAssignment variant,
        IReadOnlyDictionary<Requirement, IReadOnlyList<EngineApi>> published,
        IReadOnlyList<string> kept,
        int types,
        ProgramDriveTally drive,
        IReadOnlyDictionary<int, IMethodDescriptor> entries,
        int starts,
        CrossedHostCallees crossed,
        IReadOnlyDictionary<string, string> realised,
        MethodDefinition? mints,
        BoundKeyBytes? bound,
        MethodDefinition? refuses,
        MeaningProgram? entered)
    {
        Description = description;
        Run = run;
        Variant = variant;
        Algorithms = kept;
        Types = types;
        Drive = drive;
        Entries = entries;
        Starts = starts;
        Crossed = crossed;
        ModuleNames = realised;
        Intern = mints;
        Bound = bound;
        Refuses = refuses;
        Entered = entered;
        _published = new Dictionary<Requirement, IReadOnlyList<EngineApi>>(published);

        if (Drive.Declared > 0)
            throw new EmissionException(
                $"The chosen Program form declared {Drive.Declared} locations of its own for the programs it wrote. "
                + "The material it declared is not the material its reader reads.");

        foreach (var (requirement, family) in _published)
        {
            var expected = description.Of(requirement).EmitsPerSlot ? run.Count : 1;
            if (family.Count != expected)
                throw new EmissionException(
                    $"{requirement} published {family.Count} APIs over {run} but it publishes {expected}.");
        }
    }

    public FormDescription Description { get; }

    public SlotRun Run { get; }

    /// <summary>Gets which slot reads which part of the program this engine runs.</summary>
    public VariantAssignment Variant { get; }

    /// <summary>Gets the written algorithms this artifact keeps by the host call that reaches each.</summary>
    public IReadOnlyList<string> Algorithms { get; }

    /// <summary>Gets where this engine's locations were placed compared with where the draw put them.</summary>
    public StateHousing? Placement { get; init; }

    /// <summary>
    /// Gets the full names of the types the kept algorithms are written in. An enclosing compile may keep them native.
    /// </summary>
    public IReadOnlyList<string> AlgorithmTypes { get; init; } = [];

    /// <summary>Gets the number of routines dropped because no root reaches them.</summary>
    public int BodiesSwept { get; init; }

    /// <summary>Gets the number of bytes of instructions in the dropped routines.</summary>
    public int BytesSwept { get; init; }

    /// <summary>Gets the number of routines whose parameters were put in a chosen order.</summary>
    public int ReorderedParameters { get; init; }

    /// <summary>Gets the number of places where this engine's bodies read a key word.</summary>
    public int KeyWordReads { get; init; }

    /// <summary>Gets the number of points in this engine's walk that write a pair of key values again.</summary>
    public int KeyWordMoveCount { get; init; }

    /// <summary>Gets the number of edges in this engine's bodies that depend on a key word predicate.</summary>
    public int KeyEdges { get; init; }

    /// <summary>
    /// Gets the number of edges in this engine's bodies that depend on a predicate relating two values the engine
    /// writes together.
    /// </summary>
    public int CorrelatedEdges { get; init; }

    /// <summary>
    /// Gets the number of edges in this engine's bodies that depend on a predicate over a relation the engine
    /// maintains.
    /// </summary>
    public int InvariantEdges { get; init; }

    public int IdentityEdges { get; init; }

    /// <summary>
    /// Gets the number of numbers in this engine's bodies that are stored as the remainder against a key word.
    /// </summary>
    public int KeyConstants { get; init; }

    /// <summary>Gets the number of numbers in this engine's bodies that are stored as a pair of literals.</summary>
    public int PlainConstants { get; init; }

    /// <summary>
    /// Gets the number of data runs of this engine that are copied masked by a keystream from key values.
    /// </summary>
    public int MaskedRuns { get; init; }

    /// <summary>Gets the number of data runs of this engine copied unmasked for each reason.</summary>
    public IReadOnlyDictionary<string, int> PlainRuns { get; init; } = new Dictionary<string, int>();

    /// <summary>Gets how many types this emission added to the module.</summary>
    public int Types { get; }

    /// <summary>Gets the result of writing the lifted programs through the chosen forms.</summary>
    public ProgramDriveTally Drive { get; }

    /// <summary>Gets the entry member of each entry-shaped program by program position.</summary>
    public IReadOnlyDictionary<int, IMethodDescriptor> Entries { get; }

    /// <summary>Gets the position of the program a running host starts.</summary>
    public int Starts { get; }

    /// <summary>Gets the position of the program that an entry written by this build enters.</summary>
    public int Enters => EngineInstruments.EntryRun ?? Starts;

    /// <summary>
    /// Gets the member the host starts the engine through. <c>null</c> means that program is not written.
    /// </summary>
    public IMethodDescriptor? Entry => Entries.GetValueOrDefault(Starts);

    public IMethodDescriptor EntryMethod =>
        Entries.TryGetValue(Enters, out var entry) ? entry : throw new NotSupportedException(Unentered());

    /// <summary>Gets how many host calls this engine declared and how many of their far sides were written.</summary>
    public CrossedHostCallees Crossed { get; }

    /// <summary>
    /// Gets the member an entry uses to pass an object to the host. <c>null</c> means this engine has none.
    /// </summary>
    public MethodDefinition? Intern { get; }

    /// <summary>Gets the binding this engine masked its own material under.</summary>
    public BoundKeyBytes? Bound { get; }

    /// <summary>Gets the reading of the running image.</summary>
    public ImageReading? Reading { get; init; }

    /// <summary>Gets how many places join the two words a value of the program is kept as.</summary>
    public int FormedValues { get; init; }

    /// <summary>Gets the numbers the engine states for its program. The program only computes with them.</summary>
    public IReadOnlySet<long> Numbers { get; init; } = new HashSet<long>();

    /// <summary>Gets the field the names fold reads its slots from.</summary>
    public FieldDefinition? NameSlots { get; init; }

    /// <summary>Gets the refusal an entry calls first. <c>null</c> means this build never stops.</summary>
    public MethodDefinition? Refuses { get; }

    public MeaningProgram? Entered { get; }

    /// <summary>Maps the name a form declared each routine under to its name in the module.</summary>
    public IReadOnlyDictionary<string, string> ModuleNames { get; }

    private string Unentered()
    {
        var said = new StringBuilder(
            $"This build's drive wrote no entry for program {Enters} and an entry into it would reach nothing. It "
            + $"wrote {Drive.ProgramCount} of {Drive.Offered} programs and an entry for "
            + $"[{string.Join(", ", Entries.Keys.Order())}]. The host starts {Starts}.");
        if (EngineInstruments.EntryRun is { } requested)
            said.Append($" The entry was set to enter program {requested} by {EngineInstruments.EntryCall}.");

        if (Drive.Reasons.Count == 0)
            return said.Append(" The drive refused nothing.").ToString();

        said.Append(" The drive refused:");
        foreach (var (reason, times) in Drive.Reasons.OrderByDescending(one => one.Value)
                     .ThenBy(one => one.Key, StringComparer.Ordinal))
            said.AppendLine().Append($"  {times}x {reason}");

        return said.ToString();
    }
}
