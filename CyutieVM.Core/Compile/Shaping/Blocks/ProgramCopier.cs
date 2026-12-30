using System.Buffers.Binary;
using AsmResolver.DotNet;
using CyutieVM.Core.Front.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Copies loops and other code of a program.</summary>
internal static class ProgramCopier
{
    private const string Purpose = "loop-copies/v1";

    /// <summary>The most instructions one method grows by.</summary>
    private const int MostInMethod = 400;

    /// <summary>The instructions a small program may grow by.</summary>
    private const int LeastInProgram = 400;

    /// <summary>The share of its size a large program may grow by for its loops.</summary>
    private const int LoopShare = 4;

    /// <summary>The share of its size a large program may grow by for its other code.</summary>
    private const int StretchShare = 8;

    /// <summary>Copies code of the given methods and starts with the program's own ones.</summary>
    public static CodeCopies Apply(
        KeySchedule keys, IReadOnlyList<MethodDefinition> bodies, IReadOnlySet<MethodDefinition> own,
        MethodDefinition? entry, bool copiesLoops, PathChooser? paths)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, sizeof(int))));
        var shuffled = bodies.ToArray();
        draw.Shuffle(shuffled);
        MethodDefinition[] ordered = [.. shuffled.OrderByDescending(own.Contains)];
        var size = bodies.Where(own.Contains).Sum(method => method.CilMethodBody!.Instructions.Count);

        var loops = copiesLoops ? ordered.Select(method => new LoopCopier(method)).ToArray() : [];
        var room = Math.Max(LeastInProgram, size / LoopShare);
        foreach (var copier in loops) room -= copier.Unroll(Math.Min(room, MostInMethod));

        // Comes before the loops are copied to give each copy of a stretch loops of its own.
        if (paths is not null)
            CopyStretches(ordered, entry, Math.Max(LeastInProgram / 2, size / StretchShare), draw, paths);

        foreach (var copier in loops) room -= copier.Copy(Math.Min(room, MostInMethod), draw);

        return new CodeCopies(
            loops.Sum(copier => copier.Unrolled), loops.Sum(copier => copier.Copied), paths?.Count ?? 0);
    }

    private static void CopyStretches(
        IReadOnlyList<MethodDefinition> bodies, MethodDefinition? entry, int room, Random draw, PathChooser paths)
    {
        // An initializer that picks a path could not be worked out while the program is built.
        var early = InitializerReach.Of(bodies);

        // A library has no start that draws a number. Each of its places picks a copy every time.
        var repeated = entry is null ? [] : RepeatedMethods.Of(bodies);
        foreach (var method in bodies)
            if (room > 0 && !early.Contains(method) && !IsStateMachine(method))
                room -= new StretchCopier(method).Copy(
                    Math.Min(room, MostInMethod), draw, paths, repeated.Contains(method));

        if (entry?.CilMethodBody is not null) paths.Start(entry);
    }

    // The compiler recognizes an await or a yield by the code around it.
    private static bool IsStateMachine(MethodDefinition method)
    {
        return method.Name == "MoveNext";
    }
}
