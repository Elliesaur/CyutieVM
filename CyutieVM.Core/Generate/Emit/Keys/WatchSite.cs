using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of the process. It leaves its number only when nobody interferes.</summary>
internal sealed class WatchSite : FactSite
{
    /// <summary>The methods one look takes.</summary>
    public const int AtOnce = 4;

    public WatchSite(FieldDefinition known, ReadOnlySpan<byte> drawn) : base(known, drawn)
    {
    }

    /// <summary>Gets the method that mixes what it finds into a hash.</summary>
    public required MethodDefinition Looks { get; init; }

    /// <summary>Gets the instructions that refer to the watched methods. Other watches have none.</summary>
    public required IReadOnlyList<CilInstruction> Taken { get; init; }

    /// <summary>Gets the field with the hashes of the names looked for.</summary>
    public FieldDefinition? Names { get; init; }

    /// <summary>
    ///     Gets the visit counter of a site that looks at a few methods per visit. It is <c>null</c> when the site
    ///     looks at all of them once.
    /// </summary>
    public FieldDefinition? Visits { get; init; }

    protected override bool ReadsOnce => Visits is null;

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var looks = Taken.Chunk(AtOnce).ToList();
        if (looks.Count == 0) looks.Add(Names is null ? [] : [.. DataRecord.Array(Names)]);

        if (Visits is not null)
        {
            TakeNext(il, hash, looks);

            return;
        }

        foreach (var takes in looks)
        {
            il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
            Look(il, hash, takes);
        }
    }

    protected override void Correction(List<CilInstruction> il)
    {
        var hash = Seed;
        var found = Visits is null ? Math.Max(1, Taken.Count) : AtOnce;
        for (var at = 0; at < found; at++) hash = Mix(hash, 0UL);

        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Close(hash))));
    }

    private void TakeNext(List<CilInstruction> il, CilLocalVariable hash, List<CilInstruction[]> looks)
    {
        var starts = looks.Select(_ => new CilInstruction(CilOpCodes.Ldloc, hash)).ToList();
        var done = new CilInstruction(CilOpCodes.Nop);
        il.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldsfld, Visits),
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Ldc_I8, 1L),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stsfld, Visits),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)looks.Count),
            new CilInstruction(CilOpCodes.Rem_Un),
            new CilInstruction(CilOpCodes.Conv_I4),
            new CilInstruction(
                CilOpCodes.Switch, starts.Select(start => (ICilLabel)new CilInstructionLabel(start)).ToList())
        ]);

        foreach (var (start, takes) in starts.Zip(looks))
        {
            il.Add(start);
            Look(il, hash, takes);
            il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)));
        }

        il.Add(done);
    }

    // The hash is on the stack already.
    private void Look(List<CilInstruction> il, CilLocalVariable hash, IEnumerable<CilInstruction> takes)
    {
        il.AddRange(takes);
        il.Add(new CilInstruction(CilOpCodes.Call, Looks));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
    }
}
