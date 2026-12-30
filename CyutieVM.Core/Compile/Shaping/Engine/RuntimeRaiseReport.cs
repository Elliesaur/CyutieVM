using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeRaiseReport : IProtectionStage
{
    public IReadOnlyList<string> RemainingRaises { get; private set; } = [];

    public string Name => "guard survivors";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        RemainingRaises = FindRaises(injected);
        return injected;
    }

    public static IReadOnlyList<string> FindRaises(IReadOnlyList<TypeDefinition> injected)
    {
        List<string> raised = [];
        foreach (var type in injected.SelfAndNested())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;
            foreach (var instruction in body.Instructions)
                if (instruction.OpCode.Code == CilCode.Newobj
                    && instruction.Operand is IMethodDescriptor { DeclaringType.Name: { } name }
                    && name.EndsWith("Exception", StringComparison.Ordinal))
                    raised.Add($"{type.Name}.{method.Name}: {name}");
        }

        return raised;
    }
}
