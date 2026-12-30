using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the delegate types whose instances reach a place declared as an object.</summary>
internal static class DelegatesAsObjects
{
    public static IReadOnlySet<string> Of(IReadOnlyList<MethodDefinition> bodies, IReadOnlySet<string> constructed)
    {
        var flowing = new HashSet<string>(StringComparer.Ordinal);
        if (constructed.Count == 0) return flowing;

        var holders = new DelegateHolders(constructed);
        foreach (var method in bodies)
        {
            if (method.CilMethodBody is not { } body || HostDelegatesRewrite.IsHostDelegateEntry(method)) continue;

            var slots = new ObjectSlots(
                body,
                false,
                (_, _, producers) =>
                {
                    foreach (var producer in producers) holders.Collect(producer.Type, flowing);
                },
                boxed => holders.Collect(boxed, flowing));
            if (!slots.Run()) flowing.Add(FrameworkTypes.DelegateName);
        }

        if (holders.SawOpenParameter) GenericArguments.Collect(bodies, holders, flowing);

        return flowing;
    }

    /// <summary>Determines whether a value of the type can never be a delegate.</summary>
    public static bool CannotBeOne(TypeSignature? type)
    {
        if (type is null || type.IsValueType || IsObjectLike(type.FullName)) return false;
        if (type is SzArrayTypeSignature or ArrayTypeSignature || type.ElementType == ElementType.String) return true;

        return type is TypeDefOrRefSignature or GenericInstanceTypeSignature
               && type.GetUnderlyingTypeDefOrRef()?.ResolveDefinition() is { IsDelegate: false } definition
               && !FrameworkTypes.IsDelegateBase(definition);
    }

    public static bool IsObjectLike(string? name)
    {
        return name is "System.Object" or "System.ICloneable" or "System.Runtime.Serialization.ISerializable"
               || FrameworkTypes.IsDelegateBaseName(name);
    }
}
