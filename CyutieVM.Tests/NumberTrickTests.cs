using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Compile.ParserTricks.Numbers;
using CyutieVM.Core.Compile.Shaping.Engine;
using Xunit;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Tests;

// One of these loads assemblies while the other lists them.
[Collection("Loaded assemblies")]
public sealed class NumberTrickTests
{
    private const int Numbers = 40;

    [Fact]
    public void EveryTrickLeavesTheNumberTheLoadHad()
    {
        var draw = new Random(7);
        foreach (var trick in ParserTrickCatalog.Tricks.OfType<NumberTrick>())
        {
            var module = new ModuleDefinition(trick.Name, KnownCorLibs.SystemRuntime_v10_0_0_0);
            var holder = new TypeDefinition(
                null, "Holder", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type);
            module.TopLevelTypes.Add(holder);
            new AssemblyDefinition(trick.Name, new Version(1, 0)).Modules.Add(module);
            List<long> meant = [];
            for (var at = 0; at < Numbers; at++)
            {
                var isWide = at % 2 == 0;
                meant.Add(isWide ? draw.NextInt64() : draw.Next(int.MinValue, int.MaxValue));
                AddLoad(holder, trick, $"M{at}", meant[at], isWide, draw);
            }

            using var stream = new MemoryStream();
            module.Write(stream);
            var loaded = Assembly.Load(stream.ToArray()).GetType("Holder")!;
            for (var at = 0; at < Numbers; at++)
                Assert.True(
                    meant[at] == (long)loaded.GetMethod($"M{at}")!.Invoke(null, null)!, $"{trick.Name}, number {at}");
        }
    }

    private static void AddLoad(
        TypeDefinition holder, NumberTrick trick, string name, long number, bool isWide, Random draw)
    {
        var method = new MethodDefinition(
            name, MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(holder.DeclaringModule!.CorLibTypeFactory.Int64));
        holder.Methods.Add(method);

        CilInstruction[] rest = [new CilInstruction(CilOpCodes.Conv_I8), new CilInstruction(CilOpCodes.Ret)];
        var load = isWide
            ? new CilInstruction(CilOpCodes.Ldc_I8, number)
            : new CilInstruction(CilOpCodes.Ldc_I4, (int)number);
        method.CilMethodBody = new CilMethodBody { InitializeLocals = true };
        method.CilMethodBody.Instructions.AddRange([load, .. rest]);

        var edit = BodyEdit.Open(method)!;
        var written = trick.Write(edit, load, rest[0], draw);
        Assert.True(edit.Replace([load, .. written, .. rest]), trick.Name);
    }
}
