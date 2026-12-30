using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents a reading of the constants one type declares. No instruction refers to them and a rewriter that keeps
///     only what code reaches drops them.
/// </summary>
internal sealed class ConstantSite : FactSite
{
    private readonly TypeDefinition _holder;
    private readonly IReadOnlyList<ulong> _values;

    /// <summary>Initializes a site over a type that declares the constants and nothing else.</summary>
    public ConstantSite(
        TypeDefinition holder, IReadOnlyList<ulong> values, FieldDefinition known, ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        _holder = holder;
        _values = values;
    }

    public override bool IsQuick => true;

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var module = _holder.DeclaringModule!;
        var importer = module.DefaultImporter;
        var fields = edit.Body.Declare(new CilLocalVariable(importer.ImportTypeSignature(typeof(FieldInfo[]))));
        var sum = edit.Fresh(StackWidth.Wide);
        var at = edit.Fresh(StackWidth.Narrow);

        il.Add(new CilInstruction(CilOpCodes.Ldtoken, _holder));
        il.Add(new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!)));
        il.Add(new CilInstruction(
            CilOpCodes.Ldc_I4, (int)(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)));
        il.Add(new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetFields), [typeof(BindingFlags)])!)));
        il.Add(new CilInstruction(CilOpCodes.Stloc, fields));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, 0L));
        il.Add(new CilInstruction(CilOpCodes.Stloc, sum));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));

        // Reflection does not promise an order. Each value is multiplied by itself with the low bit set and the
        // products are summed.
        var test = new CilInstruction(CilOpCodes.Ldloc, at);
        il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test)));
        var step = new CilInstruction(CilOpCodes.Ldloc, fields);
        il.Add(step);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        il.Add(new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetRawConstantValue))!)));
        il.Add(new CilInstruction(CilOpCodes.Unbox_Any, module.CorLibTypeFactory.Int64.ToTypeDefOrRef()));
        il.Add(new CilInstruction(CilOpCodes.Dup));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, 1L));
        il.Add(new CilInstruction(CilOpCodes.Or));
        il.Add(new CilInstruction(CilOpCodes.Mul));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, sum));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, sum));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));
        il.Add(test);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, fields));
        il.Add(new CilInstruction(CilOpCodes.Ldlen));
        il.Add(new CilInstruction(CilOpCodes.Conv_I4));
        il.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(step)));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, sum));
        Mix(il, hash);
    }

    protected override void Correction(List<CilInstruction> il)
    {
        var sum = 0UL;
        foreach (var value in _values) sum = unchecked(sum + (value * (value | 1UL)));

        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Close(Mix(Seed, sum)))));
    }
}
