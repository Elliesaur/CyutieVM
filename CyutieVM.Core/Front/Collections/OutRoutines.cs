namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Replaces framework members with out parameters by members that return values. The host cannot return an address.
/// </summary>
// The Try routines repeat one shape because a shared routine would need the member as a delegate.
internal static class OutRoutines
{
    public static bool StackTryPop<T>(Stack<T> stack, out T item)
    {
        if (stack.Count == 0)
        {
            item = default!;
            return false;
        }

        item = stack.Pop();
        return true;
    }

    public static bool StackTryPeek<T>(Stack<T> stack, out T item)
    {
        if (stack.Count == 0)
        {
            item = default!;
            return false;
        }

        item = stack.Peek();
        return true;
    }

    public static bool QueueTryDequeue<T>(Queue<T> queue, out T item)
    {
        if (queue.Count == 0)
        {
            item = default!;
            return false;
        }

        item = queue.Dequeue();
        return true;
    }

    public static bool QueueTryPeek<T>(Queue<T> queue, out T item)
    {
        if (queue.Count == 0)
        {
            item = default!;
            return false;
        }

        item = queue.Peek();
        return true;
    }

    // CoreCLR lists the root first among the unordered items. That item is used if it matches Peek's element and
    // otherwise the items are searched for the least priority.
    public static bool PriorityQueueTryDequeue<TElement, TPriority>(
        PriorityQueue<TElement, TPriority> queue, out TElement element, out TPriority priority)
    {
        if (queue.Count == 0)
        {
            element = default!;
            priority = default!;
            return false;
        }

        var root = queue.Peek();
        var searching = false;
        priority = default!;
        foreach (var (candidate, held) in queue.UnorderedItems)
        {
            if (searching)
            {
                if (queue.Comparer.Compare(held, priority) < 0) priority = held;

                continue;
            }

            priority = held;
            if (EqualityComparer<TElement>.Default.Equals(candidate, root)) break;

            searching = true;
        }

        element = queue.Dequeue();
        return true;
    }

    public static bool PriorityQueueTryPeek<TElement, TPriority>(
        PriorityQueue<TElement, TPriority> queue, out TElement element, out TPriority priority)
    {
        if (queue.Count == 0)
        {
            element = default!;
            priority = default!;
            return false;
        }

        element = queue.Peek();
        var searching = false;
        priority = default!;
        foreach (var (candidate, held) in queue.UnorderedItems)
        {
            if (searching)
            {
                if (queue.Comparer.Compare(held, priority) < 0) priority = held;

                continue;
            }

            priority = held;
            if (EqualityComparer<TElement>.Default.Equals(candidate, element)) break;

            searching = true;
        }

        return true;
    }

    // Two lookups give the same result as one when a single thread reads the dictionary.
    public static bool DictionaryTryGetValue<TKey, TValue>(
        Dictionary<TKey, TValue> dictionary, TKey key, out TValue value)
        where TKey : notnull
    {
        if (!dictionary.ContainsKey(key))
        {
            value = default!;
            return false;
        }

        value = dictionary[key];
        return true;
    }

    public static bool AnyDictionaryTryGetValue<TKey, TValue>(
        IDictionary<TKey, TValue> dictionary, TKey key, out TValue value)
    {
        if (!dictionary.ContainsKey(key))
        {
            value = default!;
            return false;
        }

        value = dictionary[key];
        return true;
    }

    public static bool ReadOnlyDictionaryTryGetValue<TKey, TValue>(
        IReadOnlyDictionary<TKey, TValue> dictionary, TKey key, out TValue value)
    {
        if (!dictionary.ContainsKey(key))
        {
            value = default!;
            return false;
        }

        value = dictionary[key];
        return true;
    }

    public static void PairDeconstruct<TKey, TValue>(KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }
}
