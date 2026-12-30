namespace CyutieVM.Core.Generate.Drive;

/// <summary>The value an engine run returned or the fault that left it.</summary>
internal sealed class DriveResult
{
    private DriveResult(ulong? word, string? raised)
    {
        Word = word;
        Raised = raised;
    }

    public ulong? Word { get; }

    public string? Raised { get; }

    public static DriveResult Of(ulong word)
    {
        return new DriveResult(word, null);
    }

    public static DriveResult Raising(string raised)
    {
        return new DriveResult(null, raised);
    }

    public override string ToString()
    {
        return Word is { } word ? $"0x{word:X} ({word})" : $"raised {Raised}";
    }
}
