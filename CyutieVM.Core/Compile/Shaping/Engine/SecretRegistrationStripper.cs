using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Empties the host call that derives a key in a build whose program has no secret.</summary>
internal sealed class SecretRegistrationStripper : IProtectionStage
{
    public string Name => "secret registration stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Strip(injected);

        return injected;
    }

    public static void Strip(IReadOnlyList<TypeDefinition> injected)
    {
        foreach (var type in injected.SelfAndNested())
        {
            // The type name is checked too because every service of the runtime registers itself through a method of
            // this name.
            if (type.Name != nameof(SecretService)) continue;

            foreach (var method in type.Methods)
            {
                if (method.Name != nameof(SecretService.RegisterInto) || method.CilMethodBody is not { } body)
                    continue;

                body.Instructions.Clear();
                body.LocalVariables.Clear();
                body.ExceptionHandlers.Clear();
                body.Instructions.Add(CilOpCodes.Ret);
                body.Instructions.CalculateOffsets();
            }
        }
    }
}
