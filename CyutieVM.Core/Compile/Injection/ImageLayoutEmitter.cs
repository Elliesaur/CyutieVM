using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the body that builds one program's image for a level to run from.</summary>
internal static class ImageLayoutEmitter
{
    internal sealed class ImageMembers
    {
        /// <summary>Gets the header's field to cell mapping.</summary>
        public required IMethodDescriptor Of { get; init; }

        /// <summary>Gets the header's field to band mapping.</summary>
        public required IMethodDescriptor Band { get; init; }

        public required IMethodDescriptor RegisterCount { get; init; }

        public required IMethodDescriptor ReturnAddress { get; init; }

        public required IMethodDescriptor HeapCursorCell { get; init; }

        public required IMethodDescriptor HeapLimitCell { get; init; }
    }

    public static void Rewrite(ModuleDefinition target, MethodDefinition made, ImageMembers reached)
    {
        var word = target.CorLibTypeFactory.Int64;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var p = made.Parameters;
        var count = p[0];
        var entry = p[1];
        var draw = p[2];
        var memory = p[3];
        var header = p[4];
        var cells = p[5];
        var heapBase = p[6];
        var heapLimit = p[7];
        var at = p[8];
        var tables = p[9];

        CilLocalVariable Local(TypeSignature of)
        {
            var local = new CilLocalVariable(of);
            body.LocalVariables.Add(local);

            return local;
        }

        var length = Local(word);
        var bands = Local(word);
        var registers = Local(word);
        var tabs = Local(word);
        var memoryBase = Local(word);
        var image = Local(word.MakeSzArrayType());
        var index = Local(target.CorLibTypeFactory.Int32);

        il.Add(CilOpCodes.Ldarg, count);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Stloc, length);

        il.Add(CilOpCodes.Ldarg, at);
        il.Add(CilOpCodes.Ldc_I8, (long)Image.HeaderCells);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, bands);

        // Each field's base is its band number times the program length above the bands.
        void PushBase(int field)
        {
            il.Add(CilOpCodes.Ldloc, bands);
            il.Add(CilOpCodes.Ldarg, header);
            il.Add(CilOpCodes.Ldc_I4, field);
            il.Add(CilOpCodes.Callvirt, reached.Band);
            il.Add(CilOpCodes.Conv_I8);
            il.Add(CilOpCodes.Ldloc, length);
            il.Add(CilOpCodes.Mul);
            il.Add(CilOpCodes.Add);
        }

        il.Add(CilOpCodes.Ldloc, bands);
        il.Add(CilOpCodes.Ldc_I8, (long)Image.InstructionBands);
        il.Add(CilOpCodes.Ldloc, length);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, registers);

        il.Add(CilOpCodes.Ldloc, registers);
        il.Add(CilOpCodes.Ldarg, draw);
        il.Add(CilOpCodes.Callvirt, reached.RegisterCount);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, tabs);

        il.Add(CilOpCodes.Ldloc, tabs);
        il.Add(CilOpCodes.Ldc_I8, (long)(Key.TableCount * Key.WordsPerTable));
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, memoryBase);

        il.Add(CilOpCodes.Ldloc, memoryBase);
        il.Add(CilOpCodes.Ldarg, cells);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldarg, at);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Newarr, word.Type);
        il.Add(CilOpCodes.Stloc, image);

        void StoreField(int field, Action push)
        {
            il.Add(CilOpCodes.Ldloc, image);
            il.Add(CilOpCodes.Ldarg, header);
            il.Add(CilOpCodes.Ldc_I4, field);
            il.Add(CilOpCodes.Callvirt, reached.Of);
            push();
            il.Add(CilOpCodes.Stelem_I8);
        }

        StoreField(Image.WordsBase, () => PushBase(Image.WordsBase));
        StoreField(Image.DestinationOffsetsBase, () => PushBase(Image.DestinationOffsetsBase));
        StoreField(Image.SourceOffsetsBase, () => PushBase(Image.SourceOffsetsBase));
        StoreField(Image.DestinationLiteralsBase, () => PushBase(Image.DestinationLiteralsBase));
        StoreField(Image.SourceLiteralsBase, () => PushBase(Image.SourceLiteralsBase));
        StoreField(Image.RegistersBase, () => il.Add(CilOpCodes.Ldloc, registers));
        StoreField(Image.TablesBase, () => il.Add(CilOpCodes.Ldloc, tabs));
        StoreField(Image.MemoryBase, () => il.Add(CilOpCodes.Ldloc, memoryBase));
        StoreField(Image.Count, () => il.Add(CilOpCodes.Ldloc, length));
        StoreField(Image.Cells, () =>
        {
            il.Add(CilOpCodes.Ldarg, cells);
            il.Add(CilOpCodes.Conv_I8);
        });
        StoreField(Image.ReturnAddress, () =>
        {
            il.Add(CilOpCodes.Ldarg, draw);
            il.Add(CilOpCodes.Callvirt, reached.ReturnAddress);
            il.Add(CilOpCodes.Conv_I8);
        });
        StoreField(Image.Entry, () =>
        {
            il.Add(CilOpCodes.Ldarg, entry);
            il.Add(CilOpCodes.Conv_I8);
        });
        StoreField(Image.Status, () => il.Add(CilOpCodes.Ldc_I8, (long)Image.Exited));

        // Every register starts at zero and its band is not written.
        Tables(il, reached, image, tables, tabs, at, index);

        // A lifted allocation reads the program break from these cells.
        EmitReserved(il, reached.HeapCursorCell, image, memoryBase, at, memory, heapBase);
        EmitReserved(il, reached.HeapLimitCell, image, memoryBase, at, memory, heapLimit);

        il.Add(CilOpCodes.Ldloc, image);
        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    private static void Tables(
        CilInstructionCollection il, ImageMembers reached, CilLocalVariable image,
        AsmResolver.DotNet.Collections.Parameter tables, CilLocalVariable tabs,
        AsmResolver.DotNet.Collections.Parameter at, CilLocalVariable index)
    {
        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        var done = new CilInstruction(CilOpCodes.Nop);

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, index);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldloc, image);
        il.Add(CilOpCodes.Ldloc, tabs);
        il.Add(CilOpCodes.Ldarg, at);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldarg, tables);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldelem_I8);
        il.Add(CilOpCodes.Stelem_I8);

        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, index);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldc_I4, Key.TableCount * Key.WordsPerTable);
        il.Add(CilOpCodes.Bge, done.CreateLabel());
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldarg, tables);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, top.CreateLabel());

        il.Add(done);
    }

    private static void EmitReserved(
        CilInstructionCollection il, IMethodDescriptor cell, CilLocalVariable image,
        CilLocalVariable memoryBase, AsmResolver.DotNet.Collections.Parameter at,
        AsmResolver.DotNet.Collections.Parameter memory, AsmResolver.DotNet.Collections.Parameter value)
    {
        il.Add(CilOpCodes.Ldloc, image);
        il.Add(CilOpCodes.Ldloc, memoryBase);
        il.Add(CilOpCodes.Ldarg, at);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldarg, memory);
        il.Add(CilOpCodes.Callvirt, cell);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldarg, value);
        il.Add(CilOpCodes.Stelem_I8);
    }
}
