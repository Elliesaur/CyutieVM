using System.Reflection;
using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one routine's reading of the code of some methods as the runtime runs it. It takes no address in the
///     image and an untouched copy of the file in other memory does not answer it.
/// </summary>
internal sealed class CodeSite : FactSite
{
    public new const int DrawnBytes = FactSite.DrawnBytes + 1;

    private readonly bool _namesType;

    /// <summary>Initializes a site over the methods in the order they are read.</summary>
    public CodeSite(
        IReadOnlyList<MethodDefinition> methods, FieldDefinition record, FieldDefinition known,
        ReadOnlySpan<byte> drawn)
        : base(known, drawn)
    {
        Methods = methods;
        Record = record;
        _namesType = (drawn[FactSite.DrawnBytes] & 1) != 0;
    }

    public IReadOnlyList<MethodDefinition> Methods { get; }

    /// <summary>Gets the field whose data the image writer fills.</summary>
    public FieldDefinition Record { get; }

    /// <summary>Returns the data of <see cref="Record" /> for the code the build wrote.</summary>
    public ulong Correct(Func<MethodDefinition, byte[]> code)
    {
        var hash = Seed;
        foreach (var method in Methods)
        foreach (var one in code(method))
            hash = Mix(hash, one);

        return Close(hash);
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        var module = Record.DeclaringModule!;
        var importer = module.DefaultImporter;
        var at = edit.Fresh(StackWidth.Narrow);
        var code = edit.Body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Byte.MakeSzArrayType()));

        Type[] handles = _namesType
            ? [typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle)]
            : [typeof(RuntimeMethodHandle)];
        var resolves = importer.ImportMethod(
            typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), handles)!);
        var opens = importer.ImportMethod(typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodBody))!);
        var reads = importer.ImportMethod(typeof(MethodBody).GetMethod(nameof(MethodBody.GetILAsByteArray))!);
        foreach (var method in Methods)
        {
            il.Add(new CilInstruction(CilOpCodes.Ldtoken, method));
            if (_namesType) il.Add(new CilInstruction(CilOpCodes.Ldtoken, method.DeclaringType!));

            il.Add(new CilInstruction(CilOpCodes.Call, resolves));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, opens));
            il.Add(new CilInstruction(CilOpCodes.Callvirt, reads));
            il.Add(new CilInstruction(CilOpCodes.Stloc, code));
            Hash(il, code, at, hash);
        }
    }

    protected override void Correction(List<CilInstruction> il)
    {
        var module = Record.DeclaringModule!;
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        il.Add(new CilInstruction(CilOpCodes.Newarr, module.CorLibTypeFactory.Int64.ToTypeDefOrRef()));
        il.Add(new CilInstruction(CilOpCodes.Dup));
        il.Add(new CilInstruction(CilOpCodes.Ldtoken, Record));
        il.Add(new CilInstruction(CilOpCodes.Call, module.DefaultImporter.ImportMethod(
            typeof(RuntimeHelpers).GetMethod(
                nameof(RuntimeHelpers.InitializeArray), [typeof(Array), typeof(RuntimeFieldHandle)])!)));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        il.Add(new CilInstruction(CilOpCodes.Ldelem_I8));
    }

    private void Hash(List<CilInstruction> il, CilLocalVariable code, CilLocalVariable at, CilLocalVariable hash)
    {
        var step = new CilInstruction(CilOpCodes.Ldloc, code);
        var tested = new CilInstruction(CilOpCodes.Ldloc, at);
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));
        il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(tested)));

        il.Add(step);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldelem_U1));
        il.Add(new CilInstruction(CilOpCodes.Conv_U8));
        Mix(il, hash);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4_1));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, at));

        il.Add(tested);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, code));
        il.Add(new CilInstruction(CilOpCodes.Ldlen));
        il.Add(new CilInstruction(CilOpCodes.Conv_I4));
        il.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(step)));
    }
}
