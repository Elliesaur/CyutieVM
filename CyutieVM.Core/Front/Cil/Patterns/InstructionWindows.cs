using AsmResolver.PE.DotNet.Cil;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil.Patterns;

/// <summary>Finds runs of adjacent instructions a sequence pattern describes.</summary>
internal static class InstructionWindows
{
    public static IEnumerable<IList<CilInstruction>> Matching(
        IList<CilInstruction> instructions, SequencePattern<CilInstruction> pattern)
    {
        var length = pattern.Elements.Count;
        for (var at = 0; at + length <= instructions.Count; at++)
        {
            var window = new ArraySegment<CilInstruction>([.. instructions.Skip(at).Take(length)]);
            if (pattern.Matches(window)) yield return window;
        }
    }
}
