using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents a routine's own way to an address inside the image from which the rest of the image is found. The
///     address is different in every run.
/// </summary>
internal sealed class AnchorSite : ImageSite
{
    public required override FieldDefinition Known { get; init; }

    /// <summary>Throws because the build cannot know an address.</summary>
    public override ulong Yields => throw new InvalidOperationException("An address differs from run to run.");

    public override ReadingForm Form => Drawn;

    public required ReadingForm Drawn { get; init; }

    /// <summary>Gets the function that lists the instructions that leave the address in a local.</summary>
    public required Func<BodyEdit, CilLocalVariable, List<CilInstruction>> Locate { get; init; }

    /// <summary>Gets the function that returns where the address lies in the image the build wrote.</summary>
    public required Func<ImageParts, uint> Rva { get; init; }

    protected override List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number)
    {
        return Locate(edit, number);
    }
}
