using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.CommandLine;
using CyutieVM.Core;
using CyutieVM.Reports;

namespace CyutieVM.Commands;

internal static class MeasureCommand
{
    public static void Run(BuildArguments build, BuildIdentity identity)
    {
        var module = InputModule.Read(build.InputPath);
        var namespaces = InputModule.MethodsWithBody(module).ToDictionary(method => method, NamespaceOf);
        AddEntryPoint(module);

        var options = BuildOptions.Create(module, build, identity);
        var program = new WholeProgramCompiler(options).Compile(module);

        new MeasureReport
        {
            Program = program,
            Input = module.Name?.ToString() ?? build.InputPath,
            Namespaces = namespaces,
            ReasonLimit = build.ReasonLimit,
            ExplainedMethods = build.ExplainedMethods
        }.Write(Console.Out);
    }

    // The compiler needs an entry point and a library has none.
    private static void AddEntryPoint(ModuleDefinition module)
    {
        var entry = new MethodDefinition(
            "Main",
            MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Int32))
        {
            CilMethodBody = new CilMethodBody { Instructions = { CilOpCodes.Ldc_I4_0, CilOpCodes.Ret } }
        };

        var type = new TypeDefinition(
            null, "CyutieVmMeasurementEntry",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);
        type.Methods.Add(entry);
        module.TopLevelTypes.Add(type);
        module.ManagedEntryPointMethod = entry;
    }

    private static string NamespaceOf(MethodDefinition method)
    {
        var type = method.DeclaringType;
        while (type?.DeclaringType is { } outer) type = outer;

        return type?.Namespace?.ToString() ?? "(none)";
    }
}
