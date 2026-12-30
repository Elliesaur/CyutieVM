namespace CyutieVM.Core.Front.Cil;

/// <summary>Represents the list of delegates a combined delegate calls.</summary>
internal sealed class DelegateChain
{
    private readonly Delegate[] _parts;

    internal DelegateChain(Delegate[] parts)
    {
        _parts = parts;
    }

    /// <summary>Returns the delegates a delegate calls in order.</summary>
    internal static Delegate[] PartsOf(Delegate? value)
    {
        if (value is null) return new Delegate[0];
        if (value.Target is DelegateChain chain) return chain._parts;

        var single = new Delegate[1];
        single[0] = value;

        return single;
    }

    internal static DelegateChain Join(Delegate first, Delegate second)
    {
        var left = PartsOf(first);
        var right = PartsOf(second);
        var all = new Delegate[left.Length + right.Length];
        for (var i = 0; i < left.Length; i++) all[i] = left[i];
        for (var i = 0; i < right.Length; i++) all[left.Length + i] = right[i];

        return new DelegateChain(all);
    }

    /// <summary>
    ///     Removes the last run of the value's parts from the source's parts. Returns <c>null</c> if there is no such
    ///     run.
    /// </summary>
    internal static Delegate[]? Rest(Delegate? source, Delegate? value)
    {
        if (source is null || value is null) return null;

        var all = PartsOf(source);
        var gone = PartsOf(value);
        var at = LastRun(all, gone);
        if (at < 0) return null;

        var left = new Delegate[all.Length - gone.Length];
        for (var i = 0; i < at; i++) left[i] = all[i];
        for (var i = at + gone.Length; i < all.Length; i++) left[i - gone.Length] = all[i];

        return left;
    }

    /// <summary>
    ///     Removes every run of the value's parts from the source's parts. Returns <c>null</c> if there is no such run.
    /// </summary>
    internal static Delegate[]? RestAll(Delegate? source, Delegate? value)
    {
        var left = Rest(source, value);
        if (left is null) return null;

        var gone = PartsOf(value);
        while (true)
        {
            var at = LastRun(left, gone);
            if (at < 0) return left;

            var fewer = new Delegate[left.Length - gone.Length];
            for (var i = 0; i < at; i++) fewer[i] = left[i];
            for (var i = at + gone.Length; i < left.Length; i++) fewer[i - gone.Length] = left[i];
            left = fewer;
        }
    }

    /// <summary>Returns a copy of the parts a delegate calls.</summary>
    internal static Delegate[] Listed(Delegate value)
    {
        if (value is null) throw new NullReferenceException();

        var parts = PartsOf(value);
        var copy = new Delegate[parts.Length];
        for (var i = 0; i < parts.Length; i++) copy[i] = parts[i];

        return copy;
    }

    internal static bool Same(Delegate? first, Delegate? second)
    {
        if (first is null || second is null) return first is null && second is null;

        var left = PartsOf(first);
        var right = PartsOf(second);
        if (left.Length != right.Length) return false;

        for (var i = 0; i < left.Length; i++)
            if (left[i] != right[i])
                return false;

        return true;
    }

    internal static int HashOf(Delegate? value)
    {
        if (value is null) return 0;

        var parts = PartsOf(value);
        var hash = 0;
        for (var i = 0; i < parts.Length; i++) hash = hash * 31 + parts[i].GetHashCode();

        return hash;
    }

    private static int LastRun(Delegate[] all, Delegate[] run)
    {
        for (var start = all.Length - run.Length; start >= 0; start--)
        {
            var matches = true;
            for (var i = 0; i < run.Length; i++)
            {
                if (all[start + i] == run[i]) continue;

                matches = false;
                break;
            }

            if (matches) return start;
        }

        return -1;
    }
}
