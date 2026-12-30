using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of one fact asked from the runtime.</summary>
internal sealed class RuntimeFactSite : FactSite
{
    public RuntimeFactSite(
        RuntimeFact fact,
        (TypeDefinition Type, MethodDefinition Method, FieldDefinition Field, string? Text) about,
        FieldDefinition record, FieldDefinition? token, FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        Fact = fact;
        About = about;
        Record = record;
        Token = token;
    }

    public override bool IsQuick => true;

    public RuntimeFact Fact { get; }

    public required MethodDefinition Asks { get; init; }

    public (TypeDefinition Type, MethodDefinition Method, FieldDefinition Field, string? Text) About { get; }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    /// <summary>Gets the field whose data is the token passed to the method.</summary>
    public FieldDefinition? Token { get; }

    public ulong Correct(ulong fact)
    {
        var hash = Mix(Seed, fact);
        if (About.Text is { } text) hash = Mix(hash, (ulong)text.Length);

        return Close(hash);
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        foreach (var taken in Asks.Signature!.ParameterTypes)
            if (taken is SzArrayTypeSignature) il.AddRange(DataRecord.Array(About.Field));
            else
                il.Add(taken.Name switch
                {
                    nameof(RuntimeTypeHandle) => new CilInstruction(CilOpCodes.Ldtoken, About.Type),
                    nameof(RuntimeMethodHandle) => new CilInstruction(CilOpCodes.Ldtoken, About.Method),
                    nameof(RuntimeFieldHandle) => new CilInstruction(CilOpCodes.Ldtoken, About.Field),
                    _ => new CilInstruction(CilOpCodes.Ldsfld, Token!)
                });

        il.Add(new CilInstruction(CilOpCodes.Call, Asks));
        Mix(il, hash);
        if (About.Text is not { } text) return;

        // The text has to be in the module for the runtime to find it.
        il.Add(new CilInstruction(CilOpCodes.Ldstr, text));
        il.Add(new CilInstruction(CilOpCodes.Callvirt, Record.DeclaringModule!.DefaultImporter.ImportMethod(
            typeof(string).GetProperty(
                nameof(string.Length), BindingFlags.Public | BindingFlags.Instance)!.GetMethod!)));
        il.Add(new CilInstruction(CilOpCodes.Conv_U8));
        Mix(il, hash);
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
