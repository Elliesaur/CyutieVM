namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's skipped or taken part of a sequence over a struct the program declares.</summary>
internal sealed class CustomPartition<T> : ICustomEnumerable<T>
{
    private readonly ICustomEnumerable<T> _source;
    private readonly int _skipped;
    private readonly int _taken;

    internal CustomPartition(ICustomEnumerable<T> source, int skipped, int taken)
    {
        _source = source;
        _skipped = skipped;
        _taken = taken;
    }

    ICustomEnumerator<T> ICustomEnumerable<T>.GetEnumerator()
    {
        return new CustomPartitionWalker<T>(_source.GetEnumerator(), _skipped, _taken);
    }
}
