using System.Runtime.Loader;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Requirements;
using Xunit;

namespace CyutieVM.Tests;

public sealed class LoopRunTests
{
    [Theory]
    [InlineData("00112233445566778899aabbccddeeff")]
    [InlineData("f0e1d2c3b4a5968778695a4b3c2d1e0f")]
    public void LoopAndCallAfterItMatchOriginal(string nonce)
    {
        var folder = Directory.CreateTempSubdirectory("cyutievm-loop-");
        try
        {
            ProtectSample(folder.FullName, nonce);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static long ExpectedSum(long count)
    {
        var sum = 0L;
        for (var at = 0L; at < count; at++) sum += (at * 3) + 7;

        return (sum * 31) + 5;
    }

    private static void ProtectSample(string folder, string nonce)
    {
        var source = Path.Combine(folder, "LoopSample.dll");
        Sample().Write(source);
        var module = ModuleDefinition.FromFile(source);
        var methods = module.GetAllTypes().Single(type => type.Name == "Loop").Methods;

        // Program bodies write each program as host IL that the engine's walk calls. A body that runs once per entry
        // then sits inside a loop that is not the program's.
        var options = new CompileOptions
        {
            Keys = KeySchedule.Reproducible("tests"u8.ToArray(), Convert.FromHexString(nonce)),
            EnableProtection = true,
            SelectedMethods = new HashSet<MethodDefinition>(methods),
            Envelope = new EngineEnvelope
            {
                FixedAt = new Dictionary<int, IReadOnlyDictionary<Requirement, string>>
                {
                    [0] = new Dictionary<Requirement, string> { [Requirement.Program] = "program-bodies" }
                }
            }
        };

        var result = new WholeProgramCompiler(options).Protect(module);
        Assert.Equal(0, result.Report.MethodsRefused);

        var written = Path.Combine(folder, "protected", "LoopSample.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        result.Write(written);

        var context = new AssemblyLoadContext("loop-run", isCollectible: true);
        try
        {
            var sum = context.LoadFromAssemblyPath(written)
                .GetType("Sample.Loop", throwOnError: true)!
                .GetMethod("Sum", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;

            foreach (var count in new[] { 0L, 1L, 5L, 100L })
                Assert.Equal(ExpectedSum(count), (long)sum.Invoke(null, [count])!);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>
    ///     Builds a library whose <c>Sum(n)</c> adds <c>3i + 7</c> for each <c>i</c> below <c>n</c> in a bottom-tested
    ///     loop and returns <c>Mix(x) = 31x + 5</c> of the total.
    /// </summary>
    private static ModuleDefinition Sample()
    {
        var host = ModuleDefinition.FromFile(typeof(LoopRunTests).Assembly.Location);
        var module = new ModuleDefinition("LoopSample.dll", (AssemblyReference)host.CorLibTypeFactory.CorLibScope);
        var assembly = new AssemblyDefinition("LoopSample", new Version(1, 0, 0, 0));
        assembly.Modules.Add(module);

        var words = module.CorLibTypeFactory;
        var type = new TypeDefinition(
            "Sample", "Loop", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            words.Object.Type);
        module.TopLevelTypes.Add(type);

        var mix = new MethodDefinition(
            "Mix", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(words.Int64, [words.Int64]))
        {
            ImplAttributes = MethodImplAttributes.NoInlining,
            CilMethodBody = new CilMethodBody()
        };
        type.Methods.Add(mix);
        var mixing = mix.CilMethodBody!.Instructions;
        mixing.Add(CilOpCodes.Ldarg_0);
        mixing.Add(CilOpCodes.Ldc_I8, 31L);
        mixing.Add(CilOpCodes.Mul);
        mixing.Add(CilOpCodes.Ldc_I8, 5L);
        mixing.Add(CilOpCodes.Add);
        mixing.Add(CilOpCodes.Ret);

        var sum = new MethodDefinition(
            "Sum", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(words.Int64, [words.Int64]))
        {
            ImplAttributes = MethodImplAttributes.NoInlining,
            CilMethodBody = new CilMethodBody()
        };
        type.Methods.Add(sum);
        var body = sum.CilMethodBody!;
        body.LocalVariables.Add(new CilLocalVariable(words.Int64));
        body.LocalVariables.Add(new CilLocalVariable(words.Int64));

        var code = body.Instructions;
        var test = new CilInstruction(CilOpCodes.Ldloc_1);
        var loop = new CilInstruction(CilOpCodes.Ldloc_0);
        code.Add(CilOpCodes.Ldc_I8, 0L);
        code.Add(CilOpCodes.Stloc_0);
        code.Add(CilOpCodes.Ldc_I8, 0L);
        code.Add(CilOpCodes.Stloc_1);
        code.Add(CilOpCodes.Br, new CilInstructionLabel(test));
        code.Add(loop);
        code.Add(CilOpCodes.Ldloc_1);
        code.Add(CilOpCodes.Ldc_I8, 3L);
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ldc_I8, 7L);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stloc_0);
        code.Add(CilOpCodes.Ldloc_1);
        code.Add(CilOpCodes.Ldc_I8, 1L);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stloc_1);
        code.Add(test);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Blt, new CilInstructionLabel(loop));
        code.Add(CilOpCodes.Ldloc_0);
        code.Add(CilOpCodes.Call, mix);
        code.Add(CilOpCodes.Ret);

        return module;
    }
}
