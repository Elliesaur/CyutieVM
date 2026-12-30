using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents one reading of the assembly. It leaves a number that is right if nothing was changed.</summary>
internal abstract class ImageSite
{
    /// <summary>Gets the field that keeps the number once the site has read.</summary>
    public abstract FieldDefinition Known { get; init; }

    /// <summary>Gets the number the site leaves where the assembly is the one the build wrote.</summary>
    public abstract ulong Yields { get; }

    public abstract ReadingForm Form { get; }

    /// <summary>Gets whether the site reads so fast that it can do so each time its routine runs.</summary>
    public virtual bool IsQuick => false;

    /// <summary>Gets whether the site has to keep its number because it takes long to read.</summary>
    public bool IsSlow => ReadsOnce && !IsQuick;

    /// <summary>
    ///     Gets or sets how often the site reads before it keeps its number. <c>null</c> means it reads once.
    /// </summary>
    public UseLimit? Uses { get; set; }

    /// <summary>Writes the instructions that leave the number in a new local of a body.</summary>
    public (List<CilInstruction> Instructions, HeldNumber Number) Write(
        BodyEdit edit, CallForms calls, HeldNumber? under = null, FieldDefinition? blank = null)
    {
        var number = edit.Fresh(StackWidth.Wide);
        var read = Read(edit, number);
        calls.Rewrite(edit.Body, read, Form);

        if (!ReadsOnce) return (read, new HeldNumber(number));

        // No call around the reading may search or allocate because that code runs whenever the routine does.
        var (il, held) = Form.Keeps.Write(edit, Known, number, read, Uses, under, blank);
        Finish(il, held);

        return (il, held);
    }

    protected virtual bool ReadsOnce => true;

    /// <summary>Lists the instructions that read and leave the number in the local.</summary>
    protected abstract List<CilInstruction> Read(BodyEdit edit, CilLocalVariable number);

    /// <summary>Adds what is done every time with the number of a site that keeps it.</summary>
    protected virtual void Finish(List<CilInstruction> il, HeldNumber number)
    {
    }
}
