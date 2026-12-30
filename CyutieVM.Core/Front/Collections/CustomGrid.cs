namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's two dimensional array with zero based bounds.</summary>
internal sealed class CustomGrid<T>
{
    private readonly T[] _cells;
    private readonly int _rows;
    private readonly int _columns;

    public CustomGrid(int rows, int columns)
    {
        if (rows < 0 || columns < 0) throw new OverflowException();

        _rows = rows;
        _columns = columns;
        _cells = new T[rows * columns];
    }

    public CustomGrid(int rows, int columns, T[] cells)
    {
        _rows = rows;
        _columns = columns;
        _cells = cells;
    }

    public int Length => _cells.Length;

    public int Rank => 2;

    public T Get(int row, int column)
    {
        if (row < 0 || row >= _rows || column < 0 || column >= _columns) throw new IndexOutOfRangeException();

        return _cells[(row * _columns) + column];
    }

    public ref T Address(int row, int column)
    {
        if (row < 0 || row >= _rows || column < 0 || column >= _columns) throw new IndexOutOfRangeException();

        return ref _cells[(row * _columns) + column];
    }

    public void Set(int row, int column, T value)
    {
        if (row < 0 || row >= _rows || column < 0 || column >= _columns) throw new IndexOutOfRangeException();

        _cells[(row * _columns) + column] = value;
    }

    // The cells are already in the framework's row by row order.
    public IEnumerable<T> Cells()
    {
        return _cells;
    }

    // Empty because a grid whose element has its own constructor is never replaced.
    public void Initialize()
    {
    }

    public int GetLength(int dimension)
    {
        if (dimension == 0) return _rows;
        if (dimension == 1) return _columns;

        throw new IndexOutOfRangeException();
    }

    public int GetUpperBound(int dimension)
    {
        return GetLength(dimension) - 1;
    }

    public int GetLowerBound(int dimension)
    {
        GetLength(dimension);

        return 0;
    }
}
