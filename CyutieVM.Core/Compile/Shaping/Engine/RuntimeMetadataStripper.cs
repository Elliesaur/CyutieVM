using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeMetadataStripper : IProtectionStage
{
    public string Name => "metadata stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Strip(injected);
        return injected;
    }

    public static void Strip(IReadOnlyList<TypeDefinition> injected)
    {
        foreach (var type in injected.SelfAndNested())
        {
            type.Properties.Clear();
            type.Events.Clear();
            if (!type.IsEnum)
                foreach (var literal in type.Fields.Where(field => field.IsLiteral).ToList())
                    type.Fields.Remove(literal);

            foreach (var method in type.Methods)
            {
                method.ParameterDefinitions.Clear();

                // Nothing declares this accessor any more. The special name flag is cleared to let the renamer treat it
                // as an ordinary method.
                if (method is { IsSpecialName: true, IsConstructor: false, IsRuntimeSpecialName: false })
                    method.Attributes &= ~MethodAttributes.SpecialName;
            }
        }
    }
}
