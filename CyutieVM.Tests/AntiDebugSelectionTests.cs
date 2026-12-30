using System.Runtime.Loader;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core;
using Xunit;

namespace CyutieVM.Tests;

public sealed class AntiDebugSelectionTests
{
    [Fact]
    public void AntiDebugSelectionMatchesOriginal()
    {
        var folder = Directory.CreateTempSubdirectory("cyutievm-anti-debug-");
        try
        {
            var source = Path.Combine(folder.FullName, "CalcSample.dll");
            Sample().Write(source);
            var module = ModuleDefinition.FromFile(source);
            var calc = module.GetAllTypes().Single(type => type.Name == "Maths").Methods.Single(method => method.Name == "Calc");

            // Offset is exported and not selected. A reader call placed in it would run as CLR code.
            var options = new CompileOptions
            {
                Keys = KeySchedule.Reproducible("tests"u8.ToArray(), new byte[16]),
                EnableProtection = true,
                SelectedMethods = new HashSet<MethodDefinition> { calc },
                AntiDebug = AntiDebugLevel.Normal
            };

            var result = new WholeProgramCompiler(options).Protect(module);
            Assert.Equal(0, result.Report.MethodsRefused);

            var written = Path.Combine(folder.FullName, "protected", "CalcSample.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            result.Write(written);

            var context = new AssemblyLoadContext("anti-debug-selection", isCollectible: true);
            try
            {
                var maths = context.LoadFromAssemblyPath(written).GetType("Sample.Maths", throwOnError: true)!;
                var invoked = maths.GetMethod("Calc")!;
                var offset = maths.GetMethod("Offset")!;

                foreach (var (a, b) in new[] { (3L, 4L), (0L, 9L), (-5L, 2L), (1000L, 1L) })
                {
                    Assert.Equal((a + b) * a, (long)invoked.Invoke(null, [a, b])!);
                    Assert.Equal(a * 3 + 7, (long)offset.Invoke(null, [a])!);
                }
            }
            finally
            {
                context.Unload();
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Builds a library with <c>Calc(a, b) = (a + b) * a</c> and <c>Offset(a) = a * 3 + 7</c>.</summary>
    private static ModuleDefinition Sample()
    {
        var host = ModuleDefinition.FromFile(typeof(AntiDebugSelectionTests).Assembly.Location);
        var module = new ModuleDefinition("CalcSample.dll", (AssemblyReference)host.CorLibTypeFactory.CorLibScope);
        var assembly = new AssemblyDefinition("CalcSample", new Version(1, 0, 0, 0));
        assembly.Modules.Add(module);

        var words = module.CorLibTypeFactory;
        var type = new TypeDefinition(
            "Sample", "Maths", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            words.Object.Type);
        module.TopLevelTypes.Add(type);

        var calc = new MethodDefinition(
            "Calc", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(words.Int64, [words.Int64, words.Int64]))
        {
            CilMethodBody = new CilMethodBody()
        };
        type.Methods.Add(calc);

        var code = calc.CilMethodBody!.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ret);

        var offset = new MethodDefinition(
            "Offset", MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(words.Int64, [words.Int64]))
        {
            CilMethodBody = new CilMethodBody()
        };
        type.Methods.Add(offset);

        code = offset.CilMethodBody!.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldc_I8, 3L);
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ldc_I8, 7L);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ret);

        return module;
    }
}
