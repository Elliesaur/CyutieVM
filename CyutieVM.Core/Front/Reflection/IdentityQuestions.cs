using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Finds the modules that compare an instance's type against a type.</summary>
internal static class IdentityQuestions
{
    private static readonly ConditionalWeakTable<ModuleDefinition, Reading> Readings = new();

    private static readonly object Locked = new();

    public static bool Applies(TypeDefinition type)
    {
        return IsPlainClass(type) && type.DeclaringModule is { } module && HasQuestions(module);
    }

    /// <summary>
    ///     Determines whether a type is an instantiable class whose bases down to <c>object</c> are all in the module.
    /// </summary>
    public static bool IsPlainClass(TypeDefinition type)
    {
        if (type.IsInterface || type.IsValueType || (type.IsAbstract && type.IsSealed)) return false;

        // A declared base may be an instantiation such as `Maybe<T>` for `Maybe<T>.Some`.
        var root = type;
        while (DeclaredBase(root) is { } above) root = above;

        return root.BaseType?.IsTypeOf("System", "Object") == true;
    }

    private static TypeDefinition? DeclaredBase(TypeDefinition type)
    {
        return type.BaseType switch
        {
            TypeDefinition plain => plain,
            TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition generic } } =>
                generic,
            _ => null
        };
    }

    private static bool HasQuestions(ModuleDefinition module)
    {
        List<TypeDefinition> types = [.. module.GetAllTypes()];
        lock (Locked)
        {
            if (Readings.TryGetValue(module, out var known) && known.Types == types.Count) return known.HasQuestions;

            var reading = new Reading(types.Count, Reads(types));
            Readings.AddOrUpdate(module, reading);

            return reading.HasQuestions;
        }
    }

    private static bool Reads(IEnumerable<TypeDefinition> types)
    {
        var getsType = false;
        var compares = false;
        foreach (var type in types)
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
                    || instruction.Operand is not IMethodDescriptor callee)
                    continue;

                getsType |= ReflectionSiteLowering.IsObjectGetType(callee);
                compares |= ReflectionSiteLowering.TryTypeEqualityKind(callee, out _);
            }

            if (getsType && compares) return true;
        }

        return false;
    }

    private sealed class Reading
    {
        public Reading(int types, bool requested)
        {
            Types = types;
            HasQuestions = requested;
        }

        public int Types { get; }

        public bool HasQuestions { get; }
    }
}
