using System.Threading.Tasks.Sources;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Vm;

/// <summary>A value task source of the blob in a form the host can store and call back into.</summary>
/// <typeparam name="T">The result type of the source.</typeparam>
public sealed class DissolvedValueTaskSource<T> : IValueTaskSource<T>, IValueTaskSource
{
    /// <summary>The entry that implements <see cref="IValueTaskSource{T}.GetResult" />.</summary>
    public const int TypedResult = 1;

    /// <summary>The entry that implements <see cref="IValueTaskSource{T}.GetStatus" />.</summary>
    public const int TypedStatus = 2;

    /// <summary>The entry that implements <see cref="IValueTaskSource{T}.OnCompleted" />.</summary>
    public const int TypedCompleted = 3;

    /// <summary>The entry that implements <see cref="IValueTaskSource.GetResult" />.</summary>
    public const int PlainResult = 4;

    /// <summary>The entry that implements <see cref="IValueTaskSource.GetStatus" />.</summary>
    public const int PlainStatus = 5;

    /// <summary>The entry that implements <see cref="IValueTaskSource.OnCompleted" />.</summary>
    public const int PlainCompleted = 6;

    /// <summary>The number of entries a state machine has.</summary>
    public const int EntryCount = 7;

    private readonly int[] _entries;
    private readonly long _object;
    private readonly int _level;

    /// <summary>Initializes a new holder for one value task source owned by the blob.</summary>
    /// <param name="address">The object's address in the machine's own memory.</param>
    /// <param name="entries">The entry of each member indexed by this type's own constants.</param>
    /// <param name="level">How many interpreters lie between those bodies and the variant.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="entries" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when it does not hold <see cref="EntryCount" /> entries.</exception>
    public DissolvedValueTaskSource(long address, int[] entries, int level)
    {
#if VMGUARDS
        if (entries is null) throw new ArgumentNullException(nameof(entries));
        if (entries.Length != EntryCount)
            throw new ArgumentException(
                $"A holder is built from {EntryCount} entries and was given {entries.Length}.",
                nameof(entries));
#endif

        _object = address;
        _entries = entries;
        _level = level;

        ShapeLibraryHost.Keep(address, level);
    }

    /// <inheritdoc />
    public T GetResult(short token)
    {
        return (T)GetResult(TypedResult, token, typeof(T))!;
    }

    /// <inheritdoc />
    public ValueTaskSourceStatus GetStatus(short token)
    {
        return (ValueTaskSourceStatus)(int)GetResult(TypedStatus, token, typeof(int))!;
    }

    /// <inheritdoc />
    public void OnCompleted(
        Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
    {
        Subscribe(TypedCompleted, continuation, state, token, flags);
    }

    void IValueTaskSource.GetResult(short token)
    {
        ShapeLibraryHost.Resume(
            _entries[PlainResult], [_object, (int)token], [typeof(long), typeof(int)], typeof(void),
            _level);
    }

    ValueTaskSourceStatus IValueTaskSource.GetStatus(short token)
    {
        return (ValueTaskSourceStatus)(int)GetResult(PlainStatus, token, typeof(int))!;
    }

    void IValueTaskSource.OnCompleted(
        Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
    {
        Subscribe(PlainCompleted, continuation, state, token, flags);
    }

    private object? GetResult(int entry, short token, Type answers)
    {
        return ShapeLibraryHost.Resume(
            _entries[entry], [_object, (int)token], [typeof(long), typeof(int)], answers, _level);
    }

    private void Subscribe(
        int entry,
        Action<object?> continuation,
        object? state,
        short token,
        ValueTaskSourceOnCompletedFlags flags)
    {
        ShapeLibraryHost.Resume(
            _entries[entry],
            [_object, continuation, state, (int)token, (int)flags],
            [typeof(long), typeof(Action<object>), typeof(object), typeof(int), typeof(int)],
            typeof(void),
            _level);
    }
}
