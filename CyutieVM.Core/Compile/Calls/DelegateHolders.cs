using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the delegate types a value of a declared type can be or hold.</summary>
internal sealed class DelegateHolders
{
    private readonly IReadOnlySet<string> _constructedNames;
    private readonly Dictionary<string, HashSet<string>> _structs = new(StringComparer.Ordinal);

    public DelegateHolders(IReadOnlySet<string> constructed)
    {
        _constructedNames = constructed;
    }

    /// <summary>Determines whether a collected type had an open generic parameter.</summary>
    public bool SawOpenParameter { get; private set; }

    /// <summary>
    ///     Adds the delegate types a value of the type can be or contain. An unknown type counts as any delegate.
    /// </summary>
    public void Collect(TypeSignature? type, HashSet<string> names)
    {
        switch (type)
        {
            case null:
                names.Add(FrameworkTypes.DelegateName);
                break;
            case GenericParameterSignature:
                SawOpenParameter = true;
                break;
            case TypeDefOrRefSignature or GenericInstanceTypeSignature:
                if (type.IsValueType) CollectStruct(type, names);
                else if (GetDelegateName(type) is { } name) names.Add(name);
                break;
        }
    }

    private string? GetDelegateName(TypeSignature type)
    {
        var made = type.ToTypeDefOrRef();
        if (FrameworkTypes.IsDelegateBase(made)) return FrameworkTypes.DelegateName;

        return made.FullName is { } name && _constructedNames.Contains(name) ? name : null;
    }

    private void CollectStruct(TypeSignature type, HashSet<string> names)
    {
        var key = type.FullName;
        if (!_structs.TryGetValue(key, out var held))
        {
            held = [];
            _structs[key] = held;
            ReadStruct(type, held);
        }

        names.UnionWith(held);
    }

    private void ReadStruct(TypeSignature type, HashSet<string> held)
    {
        var instance = type as GenericInstanceTypeSignature;
        if (instance is not null)
            foreach (var argument in instance.TypeArguments)
                Collect(argument, held);

        var definition = instance?.GenericType as TypeDefinition ?? (type as TypeDefOrRefSignature)?.Type as TypeDefinition;
        if (definition is null) return;

        var context = instance is null ? default : AsmResolver.DotNet.Signatures.GenericContext.FromType(instance);
        foreach (var field in definition.Fields)
        {
            if (field.IsStatic || field.Signature?.FieldType is not { } fieldType) continue;

            Collect(instance is null ? fieldType : fieldType.InstantiateGenericTypes(context), held);
        }
    }
}
