namespace CyutieVM.Core.Compile.Injection;

/// <summary>Builds member names that look like those of a textbook virtual machine.</summary>
internal static class MisleadingName
{
    private static readonly string[] Parts =
    [
        "Opcode", "Handler", "Operand", "Register", "Frame", "Stack", "Block", "Bytecode",
        "Instruction", "Context", "Interpreter", "Decoder", "Dispatch", "Relocation", "Verifier", "Constant"
    ];

    private static readonly string[] Verbs =
    [
        "Decode", "Dispatch", "Execute", "Fetch", "Step", "Push", "Pop", "Load",
        "Store", "Jump", "Branch", "Call", "Return", "Enter", "Leave", "Resolve",
        "Bind", "Patch", "Relocate", "Verify", "Advance", "Rewind", "Spill", "Reload",
        "Widen", "Narrow", "Emit", "Read", "Write", "Reset", "Align", "Commit"
    ];

    private static readonly string[] Holders =
    [
        "Slot", "Entry", "Table", "Pointer", "Cursor", "Window", "Chain", "Map",
        "Buffer", "Descriptor", "Header", "Index", "Offset", "Base", "Limit", "Depth",
        "Width", "Pair", "Word", "Count", "Bound", "Mask", "Shift", "Field",
        "Cell", "Page", "Span", "Run", "List", "Set", "Queue", "Scope"
    ];

    private static readonly string[] Qualifiers =
    [
        "", "", "", "", "", "", "Wide", "Narrow",
        "Signed", "Unsigned", "Checked", "Fast", "Cold", "Inline", "Boxed", "Raw"
    ];

    public static string Of(ulong word)
    {
        var part = Parts[(int)(word & 15)];
        var holder = Holders[(int)(word >> 4 & 31)];
        var qualifier = Qualifiers[(int)(word >> 9 & 15)];
        var acts = (word >> 13 & 3) != 0;
        var verb = Verbs[(int)(word >> 15 & 31)];

        return acts
            ? $"{verb}{part}{holder}{qualifier}{Suffix(word >> 20)}"
            : $"{part}{holder}{qualifier}{Suffix(word >> 20)}";
    }

    private static string Suffix(ulong word)
    {
        return (word % 5) switch
        {
            0 or 1 or 2 => "",
            3 => $"{2 + (word / 5 % 7)}",
            _ => $"Of{Parts[(int)(word / 5 % (ulong)Parts.Length)]}"
        };
    }
}
