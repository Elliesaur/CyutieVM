namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's lookup interface for a program struct.</summary>
internal interface ICustomLookup<TKey, T> : ICustomEnumerable<ICustomGrouping<TKey, T>>
{
    int Count { get; }

    ICustomEnumerable<T> this[TKey key] { get; }

    bool Contains(TKey key);
}
