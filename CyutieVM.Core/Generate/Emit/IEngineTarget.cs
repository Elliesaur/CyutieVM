using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Receives the engine that a form emits as operations over values.</summary>
internal interface IEngineTarget
{
    /// <summary>Sets the slot that qualifies every name declared after it. <c>null</c> means none.</summary>
    void Qualifying(int? slot);

    /// <summary>Sets the requirement whose reader declares what follows. <c>null</c> means the drive's own.</summary>
    void Serving(Requirement? requirement);

    /// <summary>Declares one location that lives as long as the engine runs.</summary>
    ApiState DeclareState(string name, MeaningType type);

    /// <summary>Declares a run of locations that the engine reads and writes by position.</summary>
    ApiState DeclareExtent(string name, MeaningType type, int locations);

    /// <summary>Declares a run of values that every entry shares. Only <see cref="Exchange" /> changes them.</summary>
    ApiState DeclareExchanged(string name, int locations);

    /// <summary>Declares a run that every entry shares in which one entry at a time writes each location.</summary>
    ApiState DeclareClaimedRun(string name, MeaningType type, int locations);

    /// <summary>
    /// Declares one location that every entry shares and only a routine run by <see cref="Once" /> writes.
    /// </summary>
    ApiState DeclareSetOnce(string name, MeaningType type);

    /// <summary>Declares that a run is written only at positions up to the value of another location.</summary>
    void BoundRun(ApiState run, ApiState reach)
    {
    }

    ApiMethod DeclareRoutine(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters);

    /// <summary>Declares an engine type that a framework resumes a stopped activation through.</summary>
    ApiShape DeclareInterface(string name, IReadOnlyList<MeaningType> held);

    MeaningValue Instance(ApiShape face, IReadOnlyList<MeaningValue> held);

    /// <summary>Gets the locations in declaration order.</summary>
    IReadOnlyList<ApiState> States { get; }

    /// <summary>Gets the declared routines in declaration order.</summary>
    IReadOnlyList<ApiMethod> Routines { get; }

    ApiMethod? CurrentRoutine { get; }

    /// <summary>Gets the declared host calls in declaration order.</summary>
    IReadOnlyList<ApiMethod> HostCalls { get; }

    ApiMethod DeclareHostCall(string name, MeaningType? result, IReadOnlyList<MeaningType> parameters);

    /// <summary>Opens a declared routine's body and returns the values it receives.</summary>
    IReadOnlyList<MeaningValue> Begin(ApiMethod routine);

    /// <summary>Closes the open body. Throws if control runs off its end.</summary>
    void End();

    /// <summary>Makes one declared routine raise and discards anything written into it.</summary>
    void Withdraw(ApiMethod routine);

    MeaningValue Constant(MeaningType type, long bits);

    /// <summary>
    ///     Returns a fixed value that one of the program's own operands states. A later pass may hide it first. It is a
    ///     number when the program only computes with it.
    /// </summary>
    MeaningValue StatedConstant(MeaningType type, long bits, bool isNumber = false)
    {
        return Constant(type, bits);
    }

    /// <summary>
    /// Writes the relation that a store site keeps its value by. Its operations count as the store's and not the
    /// program's.
    /// </summary>
    MeaningValue Relating(Func<MeaningValue> write);

    /// <summary>Writes a value read from the location of the running body's frame.</summary>
    MeaningValue FrameWord();

    /// <summary>
    ///     Returns the value that two words make up. A target that keeps them apart joins them only where something
    ///     reads the value.
    /// </summary>
    MeaningValue Split(MeaningValue masked, MeaningValue mask, ValueCode code = default)
    {
        return Join(this, masked, mask, code);
    }

    /// <summary>Writes the value that two words make up in a code.</summary>
    static MeaningValue Join(IEngineTarget target, MeaningValue masked, MeaningValue mask, ValueCode code)
    {
        var word = target.Compute(MeaningEffect.Xor, WordMasks.Word, [masked, mask]);
        if (code == ValueCode.None) return word;

        return target.Compute(
            code.Offsets ? MeaningEffect.Subtract : MeaningEffect.Xor,
            WordMasks.Word,
            [word, target.Constant(WordMasks.Word, unchecked((long)code.Constant))]);
    }

    /// <summary>Returns the two words a value is kept apart as. <c>null</c> means it is one word.</summary>
    MaskedWord? PartsOf(MeaningValue value)
    {
        return null;
    }

    MeaningValue Compute(MeaningEffect effect, MeaningType type, IReadOnlyList<MeaningValue> operands);

    MeaningValue Compare(MeaningRelation relation, MeaningValue left, MeaningValue right);

    MeaningValue Read(ApiState state, MeaningValue? at = null);

    void Write(ApiState state, MeaningValue value, MeaningValue? at = null);

    void WriteRun(ApiState extent, long from, IReadOnlyList<long> words);

    /// <summary>
    /// Writes a value to one position of an exchanged run if it contains the expected value. Returns what it contained.
    /// </summary>
    MeaningValue Exchange(ApiState state, MeaningValue at, MeaningValue expected, MeaningValue replacement);

    /// <summary>Creates a value of the dynamic class obtained at a location while the engine runs.</summary>
    MeaningValue Allocate(MeaningValue where);

    /// <summary>Releases an obtained value. Nothing reaches it afterwards.</summary>
    void Release(MeaningValue allocated);

    MeaningValue? Call(ApiMethod entry, IReadOnlyList<MeaningValue> arguments);

    /// <summary>
    ///     Lets a routine that sends a number on to other routines look them up in a book. A target that has no books
    ///     keeps the body the routine has.
    /// </summary>
    void UseBook(ApiMethod routine, IReadOnlyList<(long Number, ApiMethod Runs)> entries)
    {
    }

    /// <summary>
    ///     Lets a routine share its body with another one. It is only called with the given number. A target that
    ///     cannot do that keeps the body the routine has.
    /// </summary>
    void ShareBody(ApiMethod routine, long number)
    {
    }

    /// <summary>Gets whether an entry of this target claims a block of its own.</summary>
    bool Isolates { get; }

    /// <summary>
    /// Gets whether the CLR runs this engine. Only then does a store site relate its value in place. When the level
    /// above compiles the engine again, the relation goes through the routine that relates over the router.
    /// </summary>
    bool RunByClr { get; }

    /// <summary>
    ///     Gets whether each place that reads or writes a location applies and removes the masks itself without calling
    ///     a routine that sees the value.
    /// </summary>
    bool RelatesAtSites { get; }

    /// <summary>
    /// Gets whether a run of this engine chooses a value of its own. The values its sites relate over fold it in.
    /// </summary>
    bool IsRunKeyed { get; }

    /// <summary>Gets the values the engine derives from its recovered seed.</summary>
    KeyWords? Keys { get; }

    /// <summary>Calls a routine the first time control arrives here and skips it every later time.</summary>
    void Once(ApiState guard, ApiMethod initializes);

    void Return(MeaningValue? value);

    void Raise(MeaningValue fault);

    EngineLabel Label();

    void Mark(EngineLabel destination);

    void GoTo(EngineLabel destination);

    void GoToWhen(MeaningValue condition, bool whenSet, EngineLabel destination);

    /// <summary>Opens a run of operations whose fault a receiver takes.</summary>
    void Protect();

    /// <summary>Closes the protected run, opens its receiver and returns the fault the receiver takes.</summary>
    MeaningValue Accept();

    /// <summary>Closes the receiver the protected run was opened for.</summary>
    void Accepted();

    /// <summary>
    /// Gets whether this target supports a filter and a clause that runs once a handler above is found.
    /// </summary>
    bool HasClauses { get; }

    /// <summary>Closes the protected run and opens a filter. Returns the fault the filter decides on.</summary>
    MeaningValue OpenFilter();

    /// <summary>
    /// Closes the filter on its verdict and opens the receiver. Returns the fault the receiver takes.
    /// </summary>
    MeaningValue CloseFilter(MeaningValue verdict);

    /// <summary>Opens a run that is left by raising. Its clause runs once a handler above has been found.</summary>
    void TryClause();

    /// <summary>Closes the run and opens its clause. The clause cannot continue past its end.</summary>
    void OpenClause();

    /// <summary>Closes the clause. The fault then continues to the handler the host found.</summary>
    void CloseClause();
}
