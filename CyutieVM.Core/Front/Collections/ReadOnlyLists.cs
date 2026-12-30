using System.Collections.ObjectModel;

namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Makes the read only list for a collection expression typed as an interface. Program struct elements use the
///     owned list itself.
/// </summary>
// Each routine is cloned alone and must not call another.
internal static class ReadOnlyLists
{
    public static ReadOnlyCollection<T> OfArray<T>(T[] items)
    {
        return Array.AsReadOnly(items);
    }

    public static ReadOnlyCollection<T> OfList<T>(List<T> items)
    {
        return items.AsReadOnly();
    }

    public static ReadOnlyCollection<T> OfOne<T>(T item)
    {
        return Array.AsReadOnly(new[] { item });
    }

    public static List<T> ListOfArray<T>(T[] items)
    {
        return new List<T>(items);
    }

    public static List<T> ListOfList<T>(List<T> items)
    {
        return items;
    }

    public static List<T> ListOfOne<T>(T item)
    {
        return new List<T> { item };
    }
}
