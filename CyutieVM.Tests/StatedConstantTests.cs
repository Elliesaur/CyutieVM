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

public sealed class StatedConstantTests
{
    /// <summary>A number that only the sample's one method contains.</summary>
    private const long SampleConstant = 0x5EED_C0DE_1234;

    [Fact]
    public void StatedNumberIsHiddenInBody()
    {
        var folder = Directory.CreateTempSubdirectory("cyutievm-stated-");
        try
        {
            ProtectSample(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void ProtectSample(string folder)
    {
        var source = Path.Combine(folder, "StatedSample.dll");
        Sample().Write(source);
        var module = ModuleDefinition.FromFile(source);
        var calc = module.GetAllTypes().Single(type => type.Name == "Stated").Methods.Single();

        var options = new CompileOptions
        {
            Keys = KeySchedule.Reproducible(
                "tests"u8.ToArray(), Convert.FromHexString("00112233445566778899aabbccddeeff")),
            EnableProtection = true,
            SelectedMethods = new HashSet<MethodDefinition> { calc },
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

        foreach (var type in result.Module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                Assert.DoesNotContain(
                    body.Instructions,
                    instruction => instruction.OpCode.Code is CilCode.Ldc_I8
                                   && instruction.Operand is long value && value == SampleConstant);

        var written = Path.Combine(folder, "protected", "StatedSample.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(written)!);
        result.Write(written);

        var context = new AssemblyLoadContext("stated-constant", isCollectible: true);
        try
        {
            var protectedCalc = context.LoadFromAssemblyPath(written)
                .GetType("Sample.Stated", throwOnError: true)!
                .GetMethod("Calc", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;

            Assert.Equal((5L + 4L) * 5L + SampleConstant, (long)protectedCalc.Invoke(null, [5L, 4L])!);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>Builds a library whose one method is <c>(a + b) * a + Stated</c>.</summary>
    private static ModuleDefinition Sample()
    {
        var host = ModuleDefinition.FromFile(typeof(StatedConstantTests).Assembly.Location);
        var module = new ModuleDefinition("StatedSample.dll", (AssemblyReference)host.CorLibTypeFactory.CorLibScope);
        var assembly = new AssemblyDefinition("StatedSample", new Version(1, 0, 0, 0));
        assembly.Modules.Add(module);

        var words = module.CorLibTypeFactory;
        var type = new TypeDefinition(
            "Sample", "Stated", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            words.Object.Type);
        module.TopLevelTypes.Add(type);

        var calc = new MethodDefinition(
            "Calc", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(words.Int64, [words.Int64, words.Int64]))
        {
            ImplAttributes = MethodImplAttributes.NoInlining
        };
        type.Methods.Add(calc);

        var body = new CilMethodBody();
        calc.CilMethodBody = body;
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Ldarg_1);
        body.Instructions.Add(CilOpCodes.Add);
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Mul);
        body.Instructions.Add(CilOpCodes.Ldc_I8, SampleConstant);
        body.Instructions.Add(CilOpCodes.Add);
        body.Instructions.Add(CilOpCodes.Ret);

        return module;
    }
}
