using AsmResolver.DotNet;
using CyutieVM.Core.EGraph;
using Echo.Code;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Represents one <c>params</c> array construction a driver has seen the start of.</summary>
internal sealed class PendingHostArray
{
    private readonly EClassId?[] _elements;

    private readonly HashSet<IVariable> _slots = [];

    internal PendingHostArray(ITypeDefOrRef elementType, int length)
    {
        ElementType = elementType;
        _elements = new EClassId?[length];
    }

    internal ITypeDefOrRef ElementType { get; }

    /// <summary>Gets how many reads of this array the run contains.</summary>
    internal int Reads { get; private set; }

    /// <summary>Gets how many of those reads the construction accounts for.</summary>
    internal int Claims { get; private set; }

    internal bool Disqualified { get; private set; }

    /// <summary>Gets a value indicating whether every index was written and nothing else reads the array.</summary>
    internal bool IsSole =>
        !Disqualified && Claims == Reads && Array.TrueForAll(_elements, element => element.HasValue);

    /// <summary>Records how many uses a construction with no slots of its own has.</summary>
    internal void Bind(int reads)
    {
        Reads += reads;
    }

    /// <summary>Records another slot of the <c>dup</c> chain that refers to this array.</summary>
    internal void Bind(IVariable slot, int reads)
    {
        _slots.Add(slot);
        Reads += reads;
    }

    internal bool Contains(IVariable? slot)
    {
        return slot is not null && _slots.Contains(slot);
    }

    internal void Claim()
    {
        Claims++;
    }

    internal void Disqualify()
    {
        Disqualified = true;
    }

    internal bool TryRecord(int index, EClassId value)
    {
        if (index < 0 || index >= _elements.Length) return false;
        if (_elements[index].HasValue) return false;

        _elements[index] = value;
        return true;
    }

    internal EClassId[] Elements()
    {
        var elements = new EClassId[_elements.Length];
        for (var i = 0; i < elements.Length; i++)
            elements[i] = _elements[i]
                          ?? throw new InvalidOperationException(
                              "A host array was read with index " + i + " unwritten in a state that "
                              + "only a claim made without IsSole can reach.");

        return elements;
    }
}
