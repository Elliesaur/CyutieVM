using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Erasure;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Removes every custom attribute row from the injected runtime except the ones the CLR reads.</summary>
internal sealed class RuntimeAttributeStripper : IProtectionStage
{
    public string Name => "attribute stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Strip(injected);
        return injected;
    }

    public static void Strip(IReadOnlyList<TypeDefinition> injected)
    {
        foreach (var type in injected.SelfAndNested())
        {
            type.CustomAttributes.Clear();
            foreach (var parameter in type.GenericParameters)
                parameter.CustomAttributes.Clear();

            foreach (var field in type.Fields)
                RuntimeReadAttributes.ClearField(field);

            foreach (var property in type.Properties)
                property.CustomAttributes.Clear();

            foreach (var @event in type.Events)
                @event.CustomAttributes.Clear();

            foreach (var method in type.Methods)
            {
                method.CustomAttributes.Clear();
                foreach (var parameter in method.ParameterDefinitions)
                    parameter.CustomAttributes.Clear();
                foreach (var parameter in method.GenericParameters)
                    parameter.CustomAttributes.Clear();
            }
        }
    }
}
