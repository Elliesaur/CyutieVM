using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ReadingFormTests
{
    [Fact]
    public void EveryFormComputesWhatItWrites()
    {
        var random = new Random(4);
        var drawn = new byte[HashForm.DrawnBytes];
        for (var index = 0; index < HashForm.Count; index++)
        {
            random.NextBytes(drawn);
            var form = new HashForm(index, drawn);
            var hash = unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue));
            var value = unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue));

            Assert.Equal(form.Of(hash, value), Run(Write(form), hash, value));
        }
    }

    [Fact]
    public void NoTwoFormsAreWrittenAlike()
    {
        var written = Enumerable.Range(0, HashForm.Count)
            .Select(index => new HashForm(index, new byte[HashForm.DrawnBytes]))
            .Select(form => string.Join(' ', Write(form).Select(instruction => instruction.OpCode)));

        Assert.Equal(HashForm.Count, written.Distinct().Count());
    }

    [Fact]
    public void AThousandDrawnReadingsAreWrittenDifferently()
    {
        const int readings = 1000;
        var module = new ModuleDefinition("Readings", KnownCorLibs.SystemRuntime_v10_0_0_0);
        var holder = new TypeDefinition(
            null, "Holder", TypeAttributes.Class, module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        var known = new FieldDefinition("Known", FieldAttributes.Static, module.CorLibTypeFactory.Int64);
        var routine = new MethodDefinition(
            "Routine", MethodAttributes.Static, MethodSignature.CreateStatic(module.CorLibTypeFactory.Void))
        {
            CilMethodBody = new CilMethodBody()
        };
        routine.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
        holder.Fields.Add(known);
        holder.Methods.Add(routine);
        module.TopLevelTypes.Add(holder);

        var random = new Random(9);
        var drawn = new byte[ReadingForm.DrawnBytes];
        HashSet<string> written = [];
        for (var at = 0; at < readings; at++)
        {
            random.NextBytes(drawn);
            var form = new ReadingForm(drawn);
            var edit = BodyEdit.Open(routine)!;
            var number = edit.Fresh(StackWidth.Wide);
            List<CilInstruction> read = [];
            form.Hash.Write(read, number, module.DefaultImporter);
            form.Close(read);
            var (il, _) = form.Keeps.Write(edit, known, number, read);
            written.Add($"{form.Calls} {string.Join(' ', il.Select(instruction => instruction.OpCode))}");
        }

        Assert.Equal(readings, written.Count);
    }

    [Fact]
    public void EveryFormGivesTheNumberBackAndReadsAgainOnceItIsDropped()
    {
        const long number = 0x3C6EF372FE94F82BL;
        const long most = 2;
        var module = new ModuleDefinition("Kept", KnownCorLibs.SystemRuntime_v10_0_0_0);
        var assembly = new AssemblyDefinition("Kept", new Version(1, 0, 0, 0)) { Modules = { module } };
        var random = new Random(16);
        var drawn = new byte[KeepForm.DrawnBytes];
        var forms = KeepForm.Count / HashForm.Count;
        for (var index = 0; index < forms; index++)
        {
            random.NextBytes(drawn);
            AddKept(module, $"Form{index}", new KeepForm(index, drawn), number, most);
        }

        using var written = new MemoryStream();
        assembly.WriteManifest(written);
        var loaded = System.Reflection.Assembly.Load(written.ToArray());
        for (var index = 0; index < forms; index++)
        {
            var type = loaded.GetType($"Form{index}")!;
            var known = type.GetField("Known")!;
            var get = type.GetMethod("Get")!;
            for (var use = 0; use < 5; use++) Assert.Equal(number, get.Invoke(null, null));

            Assert.Equal(most + 1, type.GetField("Reads")!.GetValue(null));
            Assert.NotEqual(number, known.GetValue(null));

            known.SetValue(null, 0L);

            Assert.Equal(number, get.Invoke(null, null));
            Assert.Equal(most + 2, type.GetField("Reads")!.GetValue(null));
        }
    }

    // Writes a type whose method returns a kept number that is hidden under another one and counts its readings.
    private static void AddKept(ModuleDefinition module, string name, KeepForm form, long number, long most)
    {
        var wide = module.CorLibTypeFactory.Int64;
        var holder = new TypeDefinition(
            null, name, TypeAttributes.Public, module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        var fields = new[] { "Known", "Uses", "Reads", "Blank" }
            .Select(field => new FieldDefinition(field, FieldAttributes.Public | FieldAttributes.Static, wide))
            .ToArray();
        var get = new MethodDefinition(
            "Get", MethodAttributes.Public | MethodAttributes.Static, MethodSignature.CreateStatic(wide))
        {
            CilMethodBody = new CilMethodBody { Instructions = { { CilOpCodes.Ldc_I8, 0L }, CilOpCodes.Ret } }
        };
        foreach (var field in fields) holder.Fields.Add(field);
        holder.Methods.Add(get);
        module.TopLevelTypes.Add(holder);

        var edit = BodyEdit.Open(get)!;
        var other = edit.Fresh(StackWidth.Wide);
        var local = edit.Fresh(StackWidth.Wide);
        CilInstruction[] read =
        [
            new CilInstruction(CilOpCodes.Ldsfld, fields[2]),
            new CilInstruction(CilOpCodes.Ldc_I8, 1L),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stsfld, fields[2]),
            new CilInstruction(CilOpCodes.Ldc_I8, number),
            new CilInstruction(CilOpCodes.Stloc, local)
        ];
        var (il, held) = form.Write(
            edit, fields[0], local, read, new UseLimit(fields[1], most), new HeldNumber(other), fields[3]);

        Assert.True(edit.Replace(
        [
            new CilInstruction(CilOpCodes.Ldc_I8, ~number),
            new CilInstruction(CilOpCodes.Stloc, other),
            .. il,
            .. held.Load(),
            new CilInstruction(CilOpCodes.Ret)
        ]));
    }

    private static List<CilInstruction> Write(HashForm form)
    {
        var module = new ModuleDefinition("Forms", KnownCorLibs.SystemRuntime_v10_0_0_0);
        List<CilInstruction> il = [];
        form.Write(il, new CilLocalVariable(module.CorLibTypeFactory.UInt64), module.DefaultImporter);

        return il;
    }

    private static ulong Run(List<CilInstruction> il, ulong hash, ulong value)
    {
        Stack<ulong> stack = new([value]);
        foreach (var instruction in il)
            switch (instruction.OpCode.Code)
            {
                case CilCode.Ldloc:
                    stack.Push(hash);
                    break;
                case CilCode.Stloc:
                    hash = stack.Pop();
                    break;
                case CilCode.Ldc_I4 or CilCode.Ldc_I8:
                    stack.Push(unchecked((ulong)Convert.ToInt64(instruction.Operand)));
                    break;
                case CilCode.Not:
                    stack.Push(~stack.Pop());
                    break;
                case CilCode.Call:
                    stack.Push(BinaryPrimitives.ReverseEndianness(stack.Pop()));
                    break;
                default:
                    var right = stack.Pop();
                    stack.Push(Apply(instruction.OpCode.Code, stack.Pop(), right));
                    break;
            }

        return hash;
    }

    private static ulong Apply(CilCode operation, ulong left, ulong right)
    {
        return unchecked(operation switch
        {
            CilCode.Add => left + right,
            CilCode.Sub => left - right,
            CilCode.Mul => left * right,
            CilCode.Xor => left ^ right,
            CilCode.Or => left | right,
            CilCode.Shl => left << (int)right,
            CilCode.Shr_Un => left >> (int)right,
            _ => throw new InvalidOperationException($"No hash is written with {operation}.")
        });
    }
}
