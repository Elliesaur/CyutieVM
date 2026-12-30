using System.Globalization;

namespace CyutieVM.CommandLine;

internal sealed class ArgumentReader
{
    private readonly string[] _arguments;
    private int _next;

    public ArgumentReader(IEnumerable<string> arguments)
    {
        _arguments = [.. arguments];
    }

    /// <summary>Gets the argument read last. The values that follow belong to that flag.</summary>
    public string Current { get; private set; } = string.Empty;

    public static CommandException Unrecognized(string argument)
    {
        return new CommandException($"unrecognized argument '{argument}'. Run with --help for the options.");
    }

    public bool Read()
    {
        if (_next == _arguments.Length) return false;

        Current = _arguments[_next++];

        return true;
    }

    public string ReadText()
    {
        return _next < _arguments.Length
            ? _arguments[_next++]
            : throw new CommandException($"{Current} needs a value. Run with --help for the options.");
    }

    public string[] ReadList()
    {
        return ReadText().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public int ReadNumber(int minimum = int.MinValue)
    {
        var text = ReadText();
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= minimum)
            return number;

        var bound = minimum == int.MinValue ? "" : $" of {minimum} or more";

        throw new CommandException($"{Current} takes a whole number{bound} but '{text}' is not one.");
    }

    public double ReadDecimal(double minimum)
    {
        var text = ReadText();

        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && number >= minimum)
            return number;

        throw new CommandException($"{Current} takes a number of {minimum} or more but '{text}' is not one.");
    }

    public T ReadChoice<T>()
        where T : struct, Enum
    {
        return ReadChoice(Enum.GetValues<T>());
    }

    public T ReadChoice<T>(params T[] choices)
        where T : struct, Enum
    {
        var text = ReadText();
        foreach (var choice in choices)
            if (string.Equals(choice.ToString(), text, StringComparison.OrdinalIgnoreCase))
                return choice;

        var names = string.Join(", ", choices.Select(choice => $"'{choice.ToString().ToLowerInvariant()}'"));

        throw new CommandException($"{Current} takes one of {names} but '{text}' is none of them.");
    }

    public bool HasValue()
    {
        return _next < _arguments.Length && !_arguments[_next].StartsWith('-');
    }
}
