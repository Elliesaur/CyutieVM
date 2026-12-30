using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.Erasure;

internal static class CustomAttributeDissolution
{
    public static void Dissolve(ModuleDefinition module)
    {
        static void Clear(IHasCustomAttribute? owner)
        {
            owner?.CustomAttributes.Clear();
        }

        static void ClearGenericParameters(IList<GenericParameter> parameters)
        {
            foreach (var parameter in parameters)
            {
                Clear(parameter);
                // C# cannot put an attribute on a constraint but other IL can.
                foreach (var constraint in parameter.Constraints)
                    Clear(constraint);
            }
        }

        // The two file-level owners no type removal can ever reach.
        Clear(module);
        Clear(module.Assembly);

        // The C# compiler never emits these but they are legal targets.
        foreach (var reference in module.AssemblyReferences) Clear(reference);
        foreach (var reference in module.ModuleReferences) Clear(reference);
        foreach (var reference in module.FileReferences) Clear(reference);
        foreach (var exported in module.ExportedTypes) Clear(exported);
        foreach (var resource in module.Resources) Clear(resource);
        foreach (var reference in module.GetImportedTypeReferences()) Clear(reference);
        foreach (var reference in module.GetImportedMemberReferences()) Clear(reference);

        foreach (var spec in module.EnumerateTableMembers<TypeSpecification>(TableIndex.TypeSpec)) Clear(spec);
        foreach (var spec in module.EnumerateTableMembers<MethodSpecification>(TableIndex.MethodSpec)) Clear(spec);
        foreach (var sig in module.EnumerateTableMembers<StandAloneSignature>(TableIndex.StandAloneSig)) Clear(sig);

        // A row that the runtime reads is kept while surviving code still refers to its type.
        var runtimeRead = RuntimeReadAttributes.StillNeeded(module);

        foreach (var type in module.GetAllTypes())
        {
            RuntimeReadAttributes.ClearExceptRuntimeRead(type, runtimeRead);
            ClearGenericParameters(type.GenericParameters);
            foreach (var implementation in type.Interfaces) Clear(implementation);
            foreach (var field in type.Fields) RuntimeReadAttributes.ClearField(field);
            foreach (var property in type.Properties) Clear(property);
            foreach (var @event in type.Events) Clear(@event);
            foreach (var method in type.Methods)
            {
                RuntimeReadAttributes.ClearMethod(method);
                // ParameterDefinitions includes the return parameter at sequence 0.
                foreach (var parameter in method.ParameterDefinitions) Clear(parameter);
                ClearGenericParameters(method.GenericParameters);
            }
        }
    }
}
