namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's grouping interface for a program struct.</summary>
internal interface ICustomGrouping<TKey, T> : ICustomEnumerable<T>
{
    TKey Key { get; }
}
