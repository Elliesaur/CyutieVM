using System.Collections;
using System.Globalization;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

/// <summary>Represents the constants of a program that the register and memory machine cannot store inline.</summary>
internal sealed class ConstantPool
{
    public ConstantPool()
        : this(new FirstRequestedNumbering<PoolLiteral, PoolLiteral>(0))
    {
    }

    private ConstantPool(FirstRequestedNumbering<PoolLiteral, PoolLiteral> literals)
    {
        Literals = literals;
        Extents = new ExtentRun(literals);
    }

    /// <summary>Gets the strings and cell runs in the order of their handles.</summary>
    public IReadOnlyList<PoolLiteral> Entries => Literals.Values;

    /// <summary>Gets how many cells each interned constant occupies.</summary>
    public IReadOnlyList<int> Extents { get; }

    public bool IsEmpty => Literals.Count == 0;

    /// <summary>Gets the numbering of the literals. Passes compiled on several threads read it.</summary>
    internal FirstRequestedNumbering<PoolLiteral, PoolLiteral> Literals { get; }

    public int Intern(string literal)
    {
        return Intern(PoolLiteral.OfText(literal));
    }

    public int Intern(IReadOnlyList<long> cells)
    {
        return Intern(PoolLiteral.OfCells(cells));
    }

    /// <summary>Gets the strings of the pool in blob order without the runs.</summary>
    public IReadOnlyList<string> Texts()
    {
        return [.. Entries.Select(entry => entry.Text).OfType<string>()];
    }

    /// <summary>Gets every entry of the pool as a string in blob order. A run gives an empty string.</summary>
    public IReadOnlyList<string> Positions()
    {
        return [.. Entries.Select(entry => entry.Text ?? string.Empty)];
    }

    /// <summary>Gets the cells of each entry in blob order. A string gives <c>null</c>.</summary>
    public IReadOnlyList<long[]?> Runs()
    {
        return [.. Entries.Select(entry => entry.Cells is { } cells ? cells.ToArray() : null)];
    }

    public long AddressOf(int cells, int number)
    {
        return TextLayout.AddressOf(cells, Extents, number);
    }

    /// <summary>Returns the first cell the heap may not pass. The constants lie above it.</summary>
    public int Limit(int cells)
    {
        return TextLayout.Limit(cells, Extents);
    }

    public static long ObjectHandleOf(int poolHandle, BoundaryLayout boundary)
    {
        return boundary.FirstObjectHandle + poolHandle;
    }

    /// <summary>Interns every constant into the fresh store of <paramref name="port" /> in handle order.</summary>
    public void DecodeInto(Port port)
    {
        for (var at = 0; at < Entries.Count; at++)
            port.Place(Entries[at].Text ?? string.Create(CultureInfo.InvariantCulture, $"\0run{at}"));
    }

    internal static ConstantPool Over(FirstRequestedNumbering<PoolLiteral, PoolLiteral> literals)
    {
        return new ConstantPool(literals);
    }

    private int Intern(PoolLiteral literal)
    {
        return Literals.NumberOf(literal, literal)
               ?? throw new InvalidOperationException("A constant pool holds every literal a program names.");
    }

    private sealed class ExtentRun : IReadOnlyList<int>
    {
        private readonly FirstRequestedNumbering<PoolLiteral, PoolLiteral> _literals;

        public ExtentRun(FirstRequestedNumbering<PoolLiteral, PoolLiteral> literals)
        {
            _literals = literals;
        }

        public int Count => _literals.Values.Count;

        public int this[int index] => _literals.Values[index].Extent;

        public IEnumerator<int> GetEnumerator()
        {
            for (var at = 0; at < Count; at++) yield return this[at];
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
