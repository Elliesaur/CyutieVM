using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

/// <summary>An open generic definition with its concrete type arguments.</summary>
internal sealed class Instantiation : IEquatable<Instantiation>
{
    private static readonly SignatureComparer Comparer = new();

    public Instantiation(IHasGenericParameters def, IReadOnlyList<TypeSignature> typeArgs)
    {
        Def = def;
        TypeArgs = typeArgs;
    }

    public IHasGenericParameters Def { get; }

    public IReadOnlyList<TypeSignature> TypeArgs { get; }

    public GenericContext Context => Def switch
    {
        MethodDefinition => new GenericContext(null, new GenericInstanceMethodSignature(TypeArgs)),
        TypeDefinition type => new GenericContext(
            new GenericInstanceTypeSignature(type, type.IsValueType, TypeArgs), null),
        _ => throw new InvalidOperationException(
            $"'{Def}' is neither a type nor a method definition and has no generic context.")
    };

    public bool Equals(Instantiation? other)
    {
        return other is not null
               && ReferenceEquals(Def, other.Def)
               && Comparer.Equals(TypeArgs, other.TypeArgs);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as Instantiation);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(
            RuntimeHelpers.GetHashCode(Def),
            Comparer.GetHashCode(TypeArgs));
    }
}
