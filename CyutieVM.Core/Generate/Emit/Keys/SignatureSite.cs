using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of the signatures of fields and methods as the runtime loaded them.</summary>
internal sealed class SignatureSite : FactSite
{
    private readonly IReadOnlyList<IMetadataMember> _members;

    public SignatureSite(
        IReadOnlyList<IMetadataMember> members, FieldDefinition record,
        FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        _members = members;
        Record = record;
    }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    public ulong Correct(Func<IMetadataMember, byte[]> signature)
    {
        var hash = Seed;
        foreach (var member in _members)
        foreach (var one in signature(member))
            hash = Mix(hash, one);

        return Close(hash);
    }

    public override bool IsQuick => true;

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var module = Record.DeclaringModule!;
        var importer = module.DefaultImporter;
        var method = importer.ImportMethod(
            typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), [typeof(RuntimeMethodHandle)])!);
        var field = importer.ImportMethod(
            typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetFieldFromHandle), [typeof(RuntimeFieldHandle)])!);
        var owner = importer.ImportMethod(typeof(MemberInfo).GetProperty(nameof(MemberInfo.Module))!.GetMethod!);
        var number = importer.ImportMethod(
            typeof(MemberInfo).GetProperty(nameof(MemberInfo.MetadataToken))!.GetMethod!);
        var resolve = importer.ImportMethod(
            typeof(Module).GetMethod(nameof(Module.ResolveSignature), [typeof(int)])!);
        var member = edit.Body.Declare(new CilLocalVariable(importer.ImportTypeSignature(typeof(MemberInfo))));
        var bytes = edit.Body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Byte.MakeSzArrayType()));
        var at = edit.Fresh(StackWidth.Narrow);

        foreach (var named in _members)
        {
            il.Add(new CilInstruction(CilOpCodes.Ldtoken, named));
            il.Add(new CilInstruction(CilOpCodes.Call, named is MethodDefinition ? method : field));
            il.Add(new CilInstruction(CilOpCodes.Stloc, member));
            il.Add(new CilInstruction(CilOpCodes.Ldloc, member));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, owner));
            il.Add(new CilInstruction(CilOpCodes.Ldloc, member));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, number));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, resolve));
            il.Add(new CilInstruction(CilOpCodes.Stloc, bytes));
            il.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
            il.Add(new CilInstruction(CilOpCodes.Stloc, at));

            // A signature is never empty.
            var step = new CilInstruction(CilOpCodes.Ldloc, bytes);
            il.Add(step);
            il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
            il.Add(new CilInstruction(CilOpCodes.Ldelem_U1));
            il.Add(new CilInstruction(CilOpCodes.Conv_U8));
            Mix(il, hash);
            il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
            il.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
            il.Add(new CilInstruction(CilOpCodes.Add));
            il.Add(new CilInstruction(CilOpCodes.Stloc, at));
            il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
            il.Add(new CilInstruction(CilOpCodes.Ldloc, bytes));
            il.Add(new CilInstruction(CilOpCodes.Ldlen));
            il.Add(new CilInstruction(CilOpCodes.Conv_I4));
            il.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(step)));
        }
    }

    // Reflection reads the record. No instruction loads its data directly.
    protected override void Correction(List<CilInstruction> il)
    {
        var module = Record.DeclaringModule!;
        var importer = module.DefaultImporter;
        il.Add(new CilInstruction(CilOpCodes.Ldtoken, Record));
        il.Add(new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
            typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetFieldFromHandle), [typeof(RuntimeFieldHandle)])!)));
        il.Add(new CilInstruction(CilOpCodes.Ldnull));
        il.Add(new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetValue), [typeof(object)])!)));
        il.Add(new CilInstruction(CilOpCodes.Unbox_Any, module.CorLibTypeFactory.Int64.ToTypeDefOrRef()));
    }
}
