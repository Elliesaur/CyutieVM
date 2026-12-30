namespace CyutieVM.Core.Generate.Emit;

/// <summary>Tracks one open body so both targets reject the same shapes.</summary>
internal sealed class EmittedBody
{
    private readonly List<EngineLabel> _labels = [];
    private readonly HashSet<EngineLabel> _markedLabels = [];

    private bool _faulted;

    public EmittedBody(ApiMethod routine)
    {
        Routine = routine;
        Reachable = true;
    }

    public ApiMethod Routine { get; }

    public bool Reachable { get; private set; }

    /// <summary>Gets whether there is an operation that control can leave from.</summary>
    public bool Current { get; private set; }

    /// <summary>Gets whether a protected run with a receiver for its faults is open.</summary>
    public bool Protecting { get; private set; }

    public bool Receiving { get; private set; }

    public bool Filtering { get; private set; }

    /// <summary>Gets whether a run is open that a clause will follow.</summary>
    public bool Cleaning { get; private set; }

    /// <summary>Gets whether the clause that follows such a run is open.</summary>
    public bool InClause { get; private set; }

    public EngineLabel Label()
    {
        var label = new EngineLabel(_labels.Count);
        _labels.Add(label);

        return label;
    }

    /// <summary>Places a destination here. Throws if this body did not create it or it was already placed.</summary>
    public void Place(EngineLabel destination)
    {
        AssertOwn(destination);

        if (!_markedLabels.Add(destination))
            throw new EmissionException($"{destination} already is placed in this body.");

        Reachable = true;
        Current = false;
    }

    /// <summary>Records one operation that control can leave from.</summary>
    public void State(bool canFault = false)
    {
        AssertReachable();

        Current = true;
        if (canFault && Protecting) _faulted = true;
    }

    /// <summary>Records that control leaves. The next operation must be placed at a destination.</summary>
    public void Left()
    {
        Reachable = false;
    }

    public void AssertOwn(EngineLabel destination)
    {
        if (destination.Ordinal >= _labels.Count || _labels[destination.Ordinal] != destination)
            throw new EmissionException($"{destination} was created for another body.");
    }

    public void AssertReachable()
    {
        if (Reachable) return;

        throw new EmissionException(
            "Control cannot reach this point because the previous operation transfers it elsewhere. Place a "
            + "destination before the next operation.");
    }

    public void AssertOpen()
    {
        AssertReachable();

        if (Current) return;

        throw new EmissionException(
            "Control leaves the operation given last but this body has given none since a destination stood here.");
    }

    public void AssertOutsideReceiver(string stated)
    {
        if (!Protecting && !Receiving && !Filtering && !Cleaning && !InClause) return;

        throw new EmissionException(
            $"A body {stated} only outside a protected run and a receiver. Leave either one through a destination "
            + "first.");
    }

    public void AssertMayRaise()
    {
        if (!Protecting && !Receiving && !Filtering) return;

        throw new EmissionException(
            "A body raises only outside a protected run, a filter and a receiver. Leave any of them through a "
            + "destination first.");
    }

    public void Protect()
    {
        AssertReachable();

        if (Protecting || Receiving || Filtering || InClause)
            throw new EmissionException("A protected run is open and a body cannot nest one inside it.");

        Protecting = true;
        _faulted = false;
    }

    /// <summary>Closes the protected run and opens the receiver that handles a fault.</summary>
    public void Accept()
    {
        if (!Protecting)
            throw new EmissionException("No protected run is open and no receiver can take a fault from one.");

        if (!_faulted)
            throw new EmissionException(
                "Nothing in this protected run can fault and its receiver could never be reached.");

        Protecting = false;
        Receiving = true;
        Reachable = true;
        Current = false;
    }

    /// <summary>Closes the protected run and opens its filter.</summary>
    public void OpenFilter()
    {
        if (!Protecting)
            throw new EmissionException("No protected run is open and no filter can decide on a fault from one.");

        Protecting = false;
        Filtering = true;
        Reachable = true;
        Current = false;
    }

    /// <summary>Closes the filter and opens the receiver.</summary>
    public void CloseFilter()
    {
        if (!Filtering)
            throw new EmissionException("No filter is open to give a verdict.");

        AssertReachable();

        Filtering = false;
        Receiving = true;
        Reachable = true;
        Current = false;
    }

    /// <summary>
    /// Opens a run whose clause executes once a handler above it is found. Throws if one is already open.
    /// </summary>
    public void TryClause()
    {
        AssertReachable();

        if (Protecting || Receiving || Filtering || Cleaning || InClause)
            throw new EmissionException("A run is open and a body cannot nest a clause inside it.");

        Cleaning = true;
    }

    /// <summary>Closes the run and opens the clause that follows it.</summary>
    public void OpenClause()
    {
        if (!Cleaning)
            throw new EmissionException("No run with a clause is open and there is no clause to open.");

        if (Protecting || Receiving || Filtering)
            throw new EmissionException("A protected run is still open and the clause cannot follow its run.");

        Cleaning = false;
        InClause = true;
        Reachable = true;
        Current = false;
    }

    public void CloseClause()
    {
        if (!InClause)
            throw new EmissionException("No clause is open to close.");

        InClause = false;
        Reachable = false;
    }

    /// <summary>Closes the receiver. Control continues past the protected region.</summary>
    public void Accepted()
    {
        if (!Receiving)
            throw new EmissionException("No receiver is open to close.");

        Receiving = false;
        Reachable = true;
    }

    public void Close()
    {
        if (Protecting || Receiving || Filtering || Cleaning || InClause)
            throw new EmissionException("This body leaves a protected run open.");

        if (Reachable)
            throw new EmissionException(
                "Control runs off the end of this body without returning or raising.");

        foreach (var label in _labels)
            if (!_markedLabels.Contains(label))
                throw new EmissionException($"{label} was created in this body and is never placed in it.");
    }
}
