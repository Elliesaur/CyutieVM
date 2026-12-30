using System.Collections;
using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>A set of methods from the pass's sources that records every lookup one compile makes.</summary>
internal sealed class ReadSet : IReadOnlySet<MethodDefinition>
{
    private readonly CompileReads _reads;
    private readonly Func<PassSources, IReadOnlySet<MethodDefinition>> _source;

    public ReadSet(CompileReads reads, Func<PassSources, IReadOnlySet<MethodDefinition>> source)
    {
        _reads = reads;
        _source = source;
    }

    public int Count => _reads.Read(sources => _source(sources).Count);

    public bool Contains(MethodDefinition item)
    {
        return _reads.Read(sources => _source(sources).Contains(item));
    }

    public IEnumerator<MethodDefinition> GetEnumerator()
    {
        return Whole().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public bool IsProperSubsetOf(IEnumerable<MethodDefinition> other)
    {
        return Whole().IsProperSubsetOf(other);
    }

    public bool IsProperSupersetOf(IEnumerable<MethodDefinition> other)
    {
        return Whole().IsProperSupersetOf(other);
    }

    public bool IsSubsetOf(IEnumerable<MethodDefinition> other)
    {
        return Whole().IsSubsetOf(other);
    }

    public bool IsSupersetOf(IEnumerable<MethodDefinition> other)
    {
        return Whole().IsSupersetOf(other);
    }

    public bool Overlaps(IEnumerable<MethodDefinition> other)
    {
        return Whole().Overlaps(other);
    }

    public bool SetEquals(IEnumerable<MethodDefinition> other)
    {
        return Whole().SetEquals(other);
    }

    private IReadOnlySet<MethodDefinition> Whole()
    {
        return _reads.Read(
            _source,
            whole => string.Join("\n", whole.Select(method => method.FullName).Order(StringComparer.Ordinal)));
    }
}
