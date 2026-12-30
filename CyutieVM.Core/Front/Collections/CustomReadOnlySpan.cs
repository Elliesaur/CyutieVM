namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's read only span with a view of part of an array.</summary>
internal readonly struct CustomReadOnlySpan<T>
{
    private readonly T[]? _array;
    private readonly int _start;
    private readonly int _length;

    public CustomReadOnlySpan(T[]? array)
    {
        _array = array;
        _start = 0;
        _length = array?.Length ?? 0;
    }

    public CustomReadOnlySpan(T[]? array, int start, int length)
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

    // C# makes this span to pass one value straight to a call. A copy of the value therefore reads like the variable.
    public CustomReadOnlySpan(ref readonly T reference)
    {
        _array = [reference];
        _start = 0;
        _length = 1;
    }

    public static CustomReadOnlySpan<T> Empty => default;

    public int Length => _length;

    public bool IsEmpty => _length == 0;

    public ref readonly T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_length) throw new IndexOutOfRangeException();

            return ref _array![_start + index];
        }
    }

    public static implicit operator CustomReadOnlySpan<T>(T[]? array)
    {
        return new CustomReadOnlySpan<T>(array);
    }

    public CustomReadOnlySpan<T> Slice(int start)
    {
        if ((uint)start > (uint)_length) throw new ArgumentOutOfRangeException();

        return new CustomReadOnlySpan<T>(_array, _start + start, _length - start);
    }

    public CustomReadOnlySpan<T> Slice(int start, int length)
    {
        if ((ulong)(uint)start + (uint)length > (uint)_length) throw new ArgumentOutOfRangeException();

        return new CustomReadOnlySpan<T>(_array, _start + start, length);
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
        return "System.ReadOnlySpan<" + typeof(T).Name + ">[" + _length + "]";
    }
}
