using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of the row numbers the runtime reports for some types, methods and fields.</summary>
internal sealed class TokenSite : FactSite
{
    private readonly IReadOnlyList<IMetadataMember> _members;

    public TokenSite(
        IReadOnlyList<IMetadataMember> members, FieldDefinition record, FieldDefinition known,
        ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        _members = members;
        Record = record;
    }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    public ulong Correct(Func<IMetadataMember, int> token)
    {
        var hash = Seed;
        foreach (var member in _members) hash = Mix(hash, (ulong)token(member));

        return Close(hash);
    }

    public override bool IsQuick => true;

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var importer = Record.DeclaringModule!.DefaultImporter;
        var type = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
        var method = importer.ImportMethod(
            typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), [typeof(RuntimeMethodHandle)])!);
        var field = importer.ImportMethod(
            typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetFieldFromHandle), [typeof(RuntimeFieldHandle)])!);
        var number = importer.ImportMethod(
            typeof(MemberInfo).GetProperty(nameof(MemberInfo.MetadataToken))!.GetMethod!);
        foreach (var member in _members)
        {
            il.Add(new CilInstruction(CilOpCodes.Ldtoken, member));
            il.Add(new CilInstruction(CilOpCodes.Call, member switch
            {
                TypeDefinition => type,
                MethodDefinition => method,
                _ => field
            }));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, number));
            il.Add(new CilInstruction(CilOpCodes.Conv_U8));
            Mix(il, hash);
        }
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
