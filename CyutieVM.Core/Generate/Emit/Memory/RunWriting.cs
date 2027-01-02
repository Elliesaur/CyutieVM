using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal static class RunWriting
{
    private const int Places = 8;

    /// <summary>Writes a read of the little endian value at a position of a run of bytes.</summary>
    public static void ReadWord(CilMethodBody body, ModuleDefinition module)
    {
        var corlib = module.CorLibTypeFactory;
        var run = Local(body, corlib.Byte.MakeSzArrayType());
        var at = Local(body, corlib.Int32);
        var il = body.Instructions;

        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Stloc, run);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        for (var place = 0; place < Places; place++)
        {
            il.Add(CilOpCodes.Ldloc, run);
            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Ldc_I4, place);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Ldelem_U1);
            il.Add(CilOpCodes.Conv_U8);
            il.Add(CilOpCodes.Ldc_I4, place * 8);
            il.Add(CilOpCodes.Shl);
            il.Add(CilOpCodes.Or);
        }
    }

    /// <summary>Writes the construction of the little endian eight byte run of a value.</summary>
    public static void WriteWord(CilMethodBody body, ModuleDefinition module)
    {
        var corlib = module.CorLibTypeFactory;
        var word = Local(body, corlib.UInt64);
        var il = body.Instructions;

        il.Add(CilOpCodes.Stloc, word);
        il.Add(CilOpCodes.Ldc_I4, Places);
        il.Add(CilOpCodes.Newarr, corlib.Byte.ToTypeDefOrRef());
        for (var place = 0; place < Places; place++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, place);
            il.Add(CilOpCodes.Ldloc, word);
            il.Add(CilOpCodes.Ldc_I4, place * 8);
            il.Add(CilOpCodes.Shr_Un);
            il.Add(CilOpCodes.Conv_U1);
            il.Add(CilOpCodes.Stelem_I1);
        }
    }

    /// <summary>Writes the clearing of a run that held a secret. The host never leaves the call out.</summary>
    public static void Clear(CilMethodBody body, ModuleDefinition module, CilLocalVariable run)
    {
        body.Instructions.Add(CilOpCodes.Ldloc, run);
        body.Instructions.Add(
            CilOpCodes.Call,
            module.DefaultImporter.ImportMethod(typeof(Array).GetMethod(nameof(Array.Clear), [typeof(Array)])!));
    }

    public static void Copy(CilMethodBody body, ModuleDefinition module, TypeSignature element)
    {
        Copy(body, module, element, false);
    }

    /// <summary>Writes a copy of a stretch of one run to the same positions of another.</summary>
    public static void CopyStretch(CilMethodBody body, ModuleDefinition module, TypeSignature element)
    {
        Copy(body, module, element, true);
    }

    private static void Copy(CilMethodBody body, ModuleDefinition module, TypeSignature element, bool positioned)
    {
        var corlib = module.CorLibTypeFactory;
        var run = element.MakeSzArrayType();
        var source = Local(body, run);
        var destination = Local(body, run);
        var from = Local(body, corlib.Int32);
        var to = Local(body, corlib.Int32);
        var count = Local(body, corlib.Int32);
        var at = Local(body, corlib.Int32);
        var il = body.Instructions;
        var type = element.ToTypeDefOrRef();

        il.Add(CilOpCodes.Stloc, count);
        if (positioned)
        {
            il.Add(CilOpCodes.Stloc, to);
            il.Add(CilOpCodes.Stloc, destination);
            il.Add(CilOpCodes.Stloc, from);
            il.Add(CilOpCodes.Stloc, source);
        }
        else
        {
            il.Add(CilOpCodes.Stloc, destination);
            il.Add(CilOpCodes.Stloc, source);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Stloc, from);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Stloc, to);
        }

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        var tested = new CilInstructionLabel();
        var done = new CilInstructionLabel();
        tested.Instruction = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, count);
        il.Add(CilOpCodes.Bge, done);

        // Each run needs its own index local. With one shared local the host's optimising compiler reads it for the
        // store address before computing it.
        il.Add(CilOpCodes.Ldloc, destination);
        il.Add(CilOpCodes.Ldloc, to);
        il.Add(CilOpCodes.Ldloc, source);
        il.Add(CilOpCodes.Ldloc, from);
        il.Add(CilOpCodes.Ldelem, type);
        il.Add(CilOpCodes.Stelem, type);

        foreach (var stepped in new[] { from, to, at })
        {
            il.Add(CilOpCodes.Ldloc, stepped);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Stloc, stepped);
        }

        il.Add(CilOpCodes.Br, tested);

        done.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static CilLocalVariable Local(CilMethodBody body, TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        body.LocalVariables.Add(local);

        return local;
    }
}
