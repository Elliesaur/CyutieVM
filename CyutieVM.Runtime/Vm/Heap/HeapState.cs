namespace CyutieVM.Core.Vm.Heap;

/// <summary>Tracks whether a block's thread is parked so that a collection may read the block.</summary>
public sealed class HeapState
{
    private readonly CollectedHeap _heap;
    private int _parked = 1;

    /// <summary>Initializes a new parked state for one block.</summary>
    /// <param name="heap">The heap the block is registered with.</param>
    /// <param name="block">The block.</param>
    /// <exception cref="ArgumentNullException">Occurs when either is <c>null</c>.</exception>
    public HeapState(CollectedHeap heap, object block)
    {
        _heap = heap;
        Block = block;
    }

    /// <summary>Gets the block this state belongs to.</summary>
    public object Block { get; }

    /// <summary>Gets whether the thread running the block is parked.</summary>
    public bool IsParked => Volatile.Read(ref _parked) != 0;

    /// <summary>Marks the thread running the block as parked.</summary>
    public void Park()
    {
        Volatile.Write(ref _parked, 1);
    }

    /// <summary>Waits for any collection in progress and marks the thread running the block as running.</summary>
    public void Unpark()
    {
        while (true)
        {
            Interlocked.Exchange(ref _parked, 0);
            if (!_heap.IsCollecting) return;

            Volatile.Write(ref _parked, 1);
            _heap.AcquireGate();
            _heap.ReleaseGate();
        }
    }

    /// <summary>Marks the thread running the block as running. The caller must hold the heap's gate.</summary>
    public void MarkRunning()
    {
        Volatile.Write(ref _parked, 0);
    }
}
