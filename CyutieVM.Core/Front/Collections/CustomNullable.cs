namespace CyutieVM.Core.Front.Collections;

internal readonly struct CustomNullable<T> : IFormattable, IEquatable<CustomNullable<T>>
    where T : struct
{
    private readonly bool _hasValue;
    private readonly T _value;

    public CustomNullable(T value)
    {
        _hasValue = true;
        _value = value;
    }

    public bool HasValue => _hasValue;

    public T Value => _hasValue ? _value : throw new InvalidOperationException("Nullable object must have a value.");

    public static object? Box(CustomNullable<T> nullable)
    {
        return nullable._hasValue ? nullable._value : null;
    }

    public static CustomNullable<T> Unbox(object? boxed)
    {
        return boxed is null ? default : new CustomNullable<T>((T)boxed);
    }

    public T GetValueOrDefault()
    {
        return _value;
    }

    public T GetValueOrDefault(T defaultValue)
    {
        return _hasValue ? _value : defaultValue;
    }

    public override string ToString()
    {
        return _hasValue ? _value.ToString() ?? string.Empty : string.Empty;
    }

    // The format comes from an interpolation and holds no brace. It can go into the composite format unescaped.
    public string ToString(string? format, IFormatProvider? formatProvider)
    {
        return _hasValue
            ? string.Format(formatProvider, format is null ? "{0}" : "{0:" + format + "}", _value)
            : string.Empty;
    }

    public bool Equals(CustomNullable<T> other)
    {
        return _hasValue
            ? other._hasValue && EqualityComparer<T>.Default.Equals(_value, other._value)
            : !other._hasValue;
    }

    public override int GetHashCode()
    {
        return _hasValue ? _value.GetHashCode() : 0;
    }
}
