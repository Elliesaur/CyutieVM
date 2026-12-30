using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>One kind of the instruction set of the executed programs.</summary>
internal sealed class ExecutedKind
{
    public ExecutedKind(
        string key,
        IReadOnlyList<MeaningOp> steps,
        IReadOnlyList<int> at,
        ExecutedFlow flow,
        MeaningProgram? begins,
        MeaningProgram? returning,
        MeaningProgram? owner,
        MeaningOp? resumes)
    {
        Key = key;
        Steps = steps;
        At = at;
        Flow = flow;
        Begins = begins;
        Returning = returning;
        Owner = owner;
        Resumes = resumes;
    }

    public string Key { get; }

    /// <summary>Gets the operations the kind runs in order.</summary>
    public IReadOnlyList<MeaningOp> Steps { get; }

    /// <summary>
    /// Gets where each operation was first met in its program. This decides the slot its writer reads.
    /// </summary>
    public IReadOnlyList<int> At { get; }

    /// <summary>Gets the number of values in a record of this kind before any turn beside it.</summary>
    public int Words => Flow.Words;

    public ExecutedFlow Flow { get; }

    /// <summary>Gets the program that this kind begins. Its handler reads the inputs back.</summary>
    public MeaningProgram? Begins { get; }

    /// <summary>Gets the program whose record the handler empties on return for a collected heap.</summary>
    public MeaningProgram? Returning { get; }

    /// <summary>Gets the program whose regions, receivers or stops the handler reads.</summary>
    public MeaningProgram? Owner { get; }

    /// <summary>Gets the invocation before this kind's first operation. The handler stores its result first.</summary>
    public MeaningOp? Resumes { get; }

    public List<ExecutedBody> Bodies { get; } = [];
}
