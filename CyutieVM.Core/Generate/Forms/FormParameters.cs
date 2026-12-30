using System.Collections.Concurrent;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>The parameters of one form and the capabilities it publishes.</summary>
internal sealed class FormParameters : IEquatable<FormParameters>
{
    private static readonly string[] KeyBytes =
        ["secret", "unlock", "password", "passphrase", "token", "credential"];

    private static readonly string[] Qualified =
        ["material", "private", "raw", "bytes", "secret"];

    private static readonly ConcurrentDictionary<string, byte> Cleared = new(StringComparer.Ordinal);

    private readonly Dictionary<string, long> _numbers;
    private readonly Dictionary<string, string> _choices;
    private readonly HashSet<string> _capabilities;

    private FormParameters(
        Dictionary<string, long> numbers, Dictionary<string, string> choices, HashSet<string> capabilities,
        ReadOnlyMemory<byte> watermark)
    {
        _numbers = numbers;
        _choices = choices;
        _capabilities = capabilities;
        Watermark = watermark;
    }

    /// <summary>Gets the mark and nonce this build was issued under.</summary>
    public ReadOnlyMemory<byte> Watermark { get; }

    public static FormParameters None { get; } = new(
        new Dictionary<string, long>(StringComparer.Ordinal),
        new Dictionary<string, string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal),
        ReadOnlyMemory<byte>.Empty);

    public IReadOnlyDictionary<string, long> Numbers => _numbers;

    public IReadOnlyDictionary<string, string> Choices => _choices;

    public IReadOnlyCollection<string> Capabilities => _capabilities;

    public FormParameters WithNumber(string name, long value)
    {
        RefuseUnnamed(name, nameof(name));
        RejectKeyBytes(name, nameof(name));
        if (_numbers.ContainsKey(name))
            throw new ArgumentException($"These parameters already state a number '{name}'.", nameof(name));

        var numbers = new Dictionary<string, long>(_numbers, StringComparer.Ordinal) { [name] = value };

        return new FormParameters(numbers, _choices, _capabilities, Watermark);
    }

    public FormParameters ChangingNumber(string name, long value)
    {
        if (!_numbers.ContainsKey(name))
            throw new ArgumentException($"These parameters state no number '{name}' to change.", nameof(name));

        var numbers = new Dictionary<string, long>(_numbers, StringComparer.Ordinal) { [name] = value };

        return new FormParameters(numbers, _choices, _capabilities, Watermark);
    }

    public FormParameters WithChoice(string name, string value)
    {
        RefuseUnnamed(name, nameof(name));
        RejectKeyBytes(name, nameof(name));
        RejectKeyBytes(value, nameof(value));
        if (_choices.ContainsKey(name))
            throw new ArgumentException($"These parameters already state a choice '{name}'.", nameof(name));

        var choices = new Dictionary<string, string>(_choices, StringComparer.Ordinal) { [name] = value };

        return new FormParameters(_numbers, choices, _capabilities, Watermark);
    }

    public FormParameters Watermarked(ReadOnlyMemory<byte> watermark)
    {
        return new FormParameters(_numbers, _choices, _capabilities, watermark);
    }

    public FormParameters Publishing(string capability)
    {
        RefuseUnnamed(capability, nameof(capability));
        RejectKeyBytes(capability, nameof(capability));
        if (_capabilities.Contains(capability))
            throw new ArgumentException(
                $"These parameters already publish '{capability}'.", nameof(capability));

        var capabilities = new HashSet<string>(_capabilities, StringComparer.Ordinal) { capability };

        return new FormParameters(_numbers, _choices, capabilities, Watermark);
    }

    public bool Publishes(string capability)
    {
        return _capabilities.Contains(capability);
    }

    public long Number(string name)
    {
        return _numbers.TryGetValue(name, out var value)
            ? value
            : throw new KeyNotFoundException($"These parameters state no number called '{name}'.");
    }

    public string Choice(string name)
    {
        return _choices.TryGetValue(name, out var value)
            ? value
            : throw new KeyNotFoundException($"These parameters state no choice called '{name}'.");
    }

    public bool Equals(FormParameters? other)
    {
        if (other is null) return false;

        if (_numbers.Count != other._numbers.Count
            || _choices.Count != other._choices.Count
            || !_capabilities.SetEquals(other._capabilities))
            return false;

        foreach (var (name, value) in _numbers)
            if (!other._numbers.TryGetValue(name, out var theirs) || value != theirs)
                return false;

        foreach (var (name, value) in _choices)
            if (!other._choices.TryGetValue(name, out var theirs)
                || !string.Equals(value, theirs, StringComparison.Ordinal))
                return false;

        return true;
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as FormParameters);
    }

    public override int GetHashCode()
    {
        var numbers = 0;
        foreach (var (name, value) in _numbers)
            numbers ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(name), value);

        var choices = 0;
        foreach (var (name, value) in _choices)
            choices ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(name), StringComparer.Ordinal.GetHashCode(value));

        var capabilities = 0;
        foreach (var capability in _capabilities)
            capabilities ^= StringComparer.Ordinal.GetHashCode(capability);

        return HashCode.Combine(numbers, choices, capabilities);
    }

    private static void RefuseUnnamed(string stated, string parameter)
    {
        if (stated.Length == 0) throw new ArgumentException("A parameter needs a name.", parameter);
    }

    private static void RejectKeyBytes(string stated, string parameter)
    {
        if (Cleared.ContainsKey(stated)) return;

        var words = Words(stated);
        for (var at = 0; at < words.Count; at++)
        {
            foreach (var refused in KeyBytes)
                if (Opens(words[at], refused))
                    throw new ArgumentException(Why(stated, refused), parameter);

            if (!Opens(words[at], "key")) continue;

            foreach (var qualifier in Qualified)
                if (Opens(words[at], "key" + qualifier)
                    || (at > 0 && Opens(words[at - 1], qualifier))
                    || (at + 1 < words.Count && Opens(words[at + 1], qualifier)))
                    throw new ArgumentException(Why(stated, qualifier + " key"), parameter);
        }

        Cleared.TryAdd(stated, 0);
    }

    private static bool Opens(string word, string refused)
    {
        return word.StartsWith(refused, StringComparison.OrdinalIgnoreCase);
    }

    private static string Why(string stated, string refused)
    {
        return $"The key material that '{refused}' refers to cannot appear in '{stated}'. Keep secrets and passwords "
            + "on the command line because a description is written down and supplied by a licensee.";
    }

    private static List<string> Words(string name)
    {
        List<string> words = [];
        var at = 0;
        while (at < name.Length)
        {
            if (!char.IsLetterOrDigit(name[at]))
            {
                at++;

                continue;
            }

            var start = at++;
            while (at < name.Length && char.IsLetterOrDigit(name[at]) && !Cuts(name, at))
                at++;

            words.Add(name[start..at]);
        }

        return words;
    }

    private static bool Cuts(string name, int at)
    {
        var rises = char.IsUpper(name[at]) && !char.IsUpper(name[at - 1]);
        var falls = at + 1 < name.Length
                    && char.IsUpper(name[at - 1])
                    && char.IsUpper(name[at])
                    && char.IsLower(name[at + 1]);

        return rises || falls;
    }
}
