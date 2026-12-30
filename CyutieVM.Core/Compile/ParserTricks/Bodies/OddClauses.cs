using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Sets a flag the runtime ignores in the clauses of the engine's handlers. A reader that compares the whole number
///     finds no clause kind it knows.
/// </summary>
internal sealed class OddClauses : ImageTrick
{
    /// <summary>The flag of a clause the runtime itself repeats. The runtime does not look for it in a file.</summary>
    private const ushort Repeated = 0x0008;

    public override string Name => "odd-clauses";

    public override ParserTrickLayer Layer => ParserTrickLayer.Handlers;

    public override OfferKind? Gives => OfferKind.Code;

    public override void Prepare(ModuleEditor module)
    {
        var found = module.FindOwners().SelectMany(type => type.Methods)
            .Where(method => module.CanMove(method) && method.CilMethodBody is { ExceptionHandlers.Count: > 0 })
            .ToList();
        module.Note(found);
        module.Describe(found);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var (row, body, _) in image.ReadBodies())
        {
            if (!image.Noted.Contains(row) || body is not CilRawFatMethodBody { HasSections: true } fat) continue;

            foreach (var section in fat.ExtraSections.Where(section => section.IsEHTable))
                foreach (var clause in ClauseShape.Places(section))
                {
                    // The flags come first in both forms of a clause and their low half is the same.
                    var flags = section.Data.AsSpan(clause, sizeof(ushort));
                    BinaryPrimitives.WriteUInt16LittleEndian(
                        flags, (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(flags) | Repeated));
                }

            image.OfferCode(row);
        }
    }
}
