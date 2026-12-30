using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Injection.Opening;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Chooses the order in which a body assigns the values it opens with.</summary>
internal sealed class RuntimeOpeningShuffler : IProtectionStage
{
    private const string Purpose = "runtime-openings/v1";

    public string Name => "opening shuffler";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Shuffle(injected, shaping.Keys);
        return injected;
    }

    public static int Shuffle(IReadOnlyList<TypeDefinition> injected, KeySchedule keys)
    {
        var bodies = injected.Methods();

        return Shuffle(bodies, keys);
    }

    public static int Shuffle(IReadOnlyList<MethodDefinition> methods, KeySchedule keys)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, 4)));
        var movable = new MovableCalls();
        var reordered = 0;

        foreach (var method in methods)
            if (method.CilMethodBody is { } body)
                reordered += Reorder(body, movable, draw);

        return reordered;
    }

    private static int Reorder(CilMethodBody body, MovableCalls movable, Random draw)
    {
        var regions = OpeningRegions.Read(body, movable);
        if (regions.Count == 0) return 0;

        foreach (var region in regions)
            Rewrite(body.Instructions, region, Order(region.Count, draw));

        // Offsets outside the regions are unchanged. They are recomputed anyway because a stale offset would give the
        // next pass a silent wrong result.
        body.Instructions.CalculateOffsets();

        return regions.Count;
    }

    private static int[] Order(int count, Random draw)
    {
        var order = new int[count];
        for (var i = 0; i < count; i++) order[i] = i;

        for (var i = count - 1; i > 0; i--)
        {
            var j = draw.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        return order;
    }

    private static void Rewrite(
        CilInstructionCollection instructions, IReadOnlyList<OpeningStatement> region, int[] order)
    {
        List<CilInstruction> rewritten = [];
        foreach (var index in order)
            for (var at = region[index].Start; at < region[index].End; at++)
                rewritten.Add(instructions[at]);

        var start = region[0].Start;
        for (var at = 0; at < rewritten.Count; at++)
            instructions[start + at] = rewritten[at];
    }
}
