using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents one virtual slot.</summary>
internal sealed class DispatchSlot
{
    private readonly List<int> _implementations = [];
    private readonly List<MethodDefinition> _methods = [];

    internal DispatchSlot(int index)
    {
        Index = index;
    }

    internal int Index { get; }

    internal IReadOnlyList<int> Implementations => _implementations;

    internal IReadOnlyList<MethodDefinition> Methods => _methods;

    internal void Add(int index, MethodDefinition method)
    {
        _implementations.Add(index);
        _methods.Add(method);
    }

    internal bool Fills(MethodDefinition method)
    {
        return _methods.Any(filler => ReferenceEquals(filler, method));
    }
}
