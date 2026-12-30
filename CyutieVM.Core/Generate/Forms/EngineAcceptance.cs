using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class EngineAcceptance
{
    /// <summary>Gets whether a method this build has no program for can still reach the blob.</summary>
    public required bool MethodWithoutProgram { get; init; }

    /// <summary>Gets whether a method kept as host code may be rewritten as a body of values.</summary>
    public required bool WordBody { get; init; }

    public required bool UnprovenRefCanLeave { get; init; }

    /// <summary>Gets whether passing a value that refers to an engine location to the host raises.</summary>
    public bool AddressCheckRaises { get; init; }

    /// <summary>Gets whether raising an object whose type no instruction states uses the object's own type.</summary>
    public bool RaiseByObject { get; init; }

    /// <summary>
    ///     Gets whether a framework value that a body writes through in place gets its own box where its slot is
    ///     created.
    /// </summary>
    public bool BoxFrameworkValueInPlace { get; init; }

    /// <summary>
    ///     Gets whether a run that an activation must complete may raise while a fault unwinds through it.
    /// </summary>
    public bool RaiseInFinally { get; init; }

    /// <summary>Gets the host call that checks whether a value is a host object or <see langword="null" />.</summary>
    public int? HostObjectCheck { get; init; }

    /// <summary>
    ///     Gets the host call an allocation uses to take heap space. It is <see langword="null" /> if the allocation
    ///     bumps a cursor.
    /// </summary>
    public int? AllocCall { get; init; }

    /// <summary>Gets whether the heap is collected and every allocation is a host call.</summary>
    public bool CollectsHeap { get; init; }

    /// <summary>Gets whether a collection may run during any host call.</summary>
    public bool CollectAtEveryCall { get; init; }

    /// <summary>
    ///     Gets whether a collection takes roots from every frame below the top that the innermost declares.
    /// </summary>
    public bool CollectorReadsFrames { get; init; }

    /// <summary>Gets whether the build itself bounds the cursor and no comparison is needed.</summary>
    public bool StaticHeapBounded { get; init; }

    /// <summary>Gets whether a catch reads what it shares with its protected run from the frame.</summary>
    public bool CatchReadsFrame { get; init; }

    /// <summary>Gets the classes of this module whose objects are passed to the host as holders.</summary>
    public HostObjectTypes HolderTypes { get; init; } = HostObjectTypes.None;

    /// <summary>
    ///     Gets whether the engine writes a long array literal's cells into the program's memory when it opens.
    /// </summary>
    public bool WritesRunsAtOpen { get; init; }

    /// <summary>
    ///     Gets whether an atomic over the engine's own memory is lowered to a load and store. Otherwise it is a
    ///     host call.
    /// </summary>
    public bool AtomicAsLoadStore { get; init; }

    public bool EntriesRunAtOnce { get; init; }
}
