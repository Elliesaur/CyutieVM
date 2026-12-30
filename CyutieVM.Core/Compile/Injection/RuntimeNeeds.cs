using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.ParserTricks.Numbers;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Represents what a compile found its program needs from the runtime copy.</summary>
internal sealed record RuntimeNeeds
{
    public bool UsesVariants { get; init; }

    /// <summary>Gets a value indicating whether this build runs its program inside an interpreter.</summary>
    public bool Deepening { get; init; }

    /// <summary>Gets a value indicating whether this build places any method at a level of its own.</summary>
    public bool Levelling { get; init; }

    /// <summary>Gets whether this compile feeds another level and writes no artifact.</summary>
    public bool FeedsNextLevel { get; init; }

    /// <summary>Gets a value indicating whether a body written as untyped code will call the runtime's raise.</summary>
    public bool Raising { get; init; }

    /// <summary>Gets a value indicating whether a secret guards a region of this build's program.</summary>
    public bool Guarding { get; init; }

    /// <summary>Gets a value indicating whether a body written as untyped code will address a cell.</summary>
    public bool Addressing { get; init; }

    /// <summary>Gets a value indicating whether a body written as untyped code will call the host.</summary>
    public bool HostCallWords { get; init; }

    public bool Hardening { get; init; }

    public InstrumentationResponse Instrumentation { get; init; } = InstrumentationResponse.Ignored;

    /// <summary>Gets a value indicating whether any host call passes a state machine to the host.</summary>
    public bool NeedsStateHolder { get; init; }

    public bool PassesValueTaskSource { get; init; }

    /// <summary>Gets how many injected bodies are written back through the IR or <c>null</c> for none.</summary>
    public int? RoundTripBodies { get; init; }

    public int RoundTripPasses { get; init; } = 1;

    /// <summary>Gets what a written back body's extraction may spend on a form other than the cheapest.</summary>
    public double HardeningBudget { get; init; } = new CompileOptions().HardeningBudget;

    /// <summary>Gets how many operator sites of one emitted engine body are rewritten in one pass.</summary>
    public int MbaBudget { get; init; } = new CompileOptions().MbaBudget;

    /// <summary>Gets how many constants of one emitted engine body are encoded in one pass.</summary>
    public int ConstantEncodingBudget { get; init; } = new CompileOptions().ConstantEncodingBudget;

    /// <summary>Gets the parser tricks that are written into the numbers of the engine.</summary>
    public IReadOnlyList<NumberTrick> NumberTricks { get; init; } = [];

    /// <summary>
    ///     Gets the percentage of always taken edges in an emitted engine that are written behind a predicate.
    /// </summary>
    public int OpaqueEdges { get; init; } = new CompileOptions().OpaqueEdges;

    /// <summary>Gets how many blocks of one body of an emitted engine are written twice.</summary>
    public int Dispersal { get; init; }

    /// <summary>Gets the forms a simplifier removes without a key value the build requested.</summary>
    public FoldableForms Foldable { get; init; } = new();

    /// <summary>Gets a value indicating whether the program's heap is collected by the written runtime.</summary>
    public bool Collecting { get; init; }

    /// <summary>Gets the calcs this build runs at a level. Each is named as a type and a member.</summary>
    public IReadOnlyList<string> OffloadedCalcs { get; init; } = [];
}
