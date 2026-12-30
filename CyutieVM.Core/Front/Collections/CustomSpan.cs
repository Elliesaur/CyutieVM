namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's span with a view of part of an array.</summary>
internal readonly struct CustomSpan<T>
{
    private readonly T[]? _array;
    private readonly int _start;
    private readonly int _length;

    public CustomSpan(T[]? array)
    {
        _array = array;
        _start = 0;
        _length = array?.Length ?? 0;
    }

    public CustomSpan(T[]? array, int start, int length)
    {
        if (array is null)
        {
            if (start != 0 || length != 0) throw new ArgumentOutOfRangeException();

            this = default;
            return;
        }

        if ((ulong)(uint)start + (uint)length > (uint)array.Length) throw new ArgumentOutOfRangeException();

        _array = array;
        _start = start;
        _length = length;
    }

    public static CustomSpan<T> Empty => default;

    public int Length => _length;

    public bool IsEmpty => _length == 0;

    public ref T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_length) throw new IndexOutOfRangeException();

            return ref _array![_start + index];
        }
    }

    public static implicit operator CustomSpan<T>(T[]? array)
    {
        return new CustomSpan<T>(array);
    }

    public static implicit operator CustomReadOnlySpan<T>(CustomSpan<T> span)
    {
        return new CustomReadOnlySpan<T>(span._array, span._start, span._length);
    }

    public CustomSpan<T> Slice(int start)
    {
        if ((uint)start > (uint)_length) throw new ArgumentOutOfRangeException();

        return new CustomSpan<T>(_array, _start + start, _length - start);
    }

    public CustomSpan<T> Slice(int start, int length)
    {
        if ((ulong)(uint)start + (uint)length > (uint)_length) throw new ArgumentOutOfRangeException();

        return new CustomSpan<T>(_array, _start + start, length);
    }

    public void Fill(T value)
    {
        for (var at = 0; at < _length; at++) _array![_start + at] = value;
    }

    public void Clear()
    {
        for (var at = 0; at < _length; at++) _array![_start + at] = default!;
    }

    public void CopyTo(CustomSpan<T> destination)
    {
        if (!TryCopyTo(destination)) throw new ArgumentException("Destination is too short.", nameof(destination));
    }

    public bool TryCopyTo(CustomSpan<T> destination)
    {
        return destination.TryCopyFrom(_array, _start, _length);
    }

    public T[] ToArray()
    {
        var copy = new T[_length];
        for (var at = 0; at < _length; at++) copy[at] = _array![_start + at];

        return copy;
    }

    // A routine reads a span of characters as text instead.
    public override string ToString()
    {
        return "System.Span<" + typeof(T).Name + ">[" + _length + "]";
    }

    // Overlapping parts of one array must copy like a memmove.
    internal bool TryCopyFrom(T[]? source, int start, int length)
    {
        if ((uint)length > (uint)_length) return false;

        if (ReferenceEquals(source, _array) && start < _start)
        {
            for (var at = length - 1; at >= 0; at--) _array![_start + at] = source![start + at];
        }
        else
        {
            for (var at = 0; at < length; at++) _array![_start + at] = source![start + at];
        }

        return true;
    }
}
