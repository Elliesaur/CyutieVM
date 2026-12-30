using AsmResolver.DotNet;

namespace CyutieVM.Core.Front.Text;

/// <summary>What reading a program's strings as runs added to it.</summary>
internal sealed class StringRuns
{
    public static StringRuns Unchanged { get; } = new();

    public TypeDefinition? Routines { get; init; }
}
