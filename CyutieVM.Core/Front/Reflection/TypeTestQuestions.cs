using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Finds the modules that test an object against a class with no virtual dispatch.</summary>
internal static class TypeTestQuestions
{
    private static readonly ConditionalWeakTable<ModuleDefinition, Reading> Readings = new();

    private static readonly object Locked = new();

    /// <summary>Determines whether a class without its own header is used in a type test.</summary>
    public static bool Applies(TypeDefinition type)
    {
        return IdentityQuestions.IsPlainClass(type)
               && GenericTypeSpecializer.ModuleOf(type) is { } module
               && HasQuestions(module);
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
        foreach (var type in types)
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.OpCode.Code is CilCode.Isinst or CilCode.Castclass
                    && TestedType(instruction.Operand) is { } target
                    && MayLackHeader(target))
                    return true;
        }

        return false;
    }

    // A class that implements an interface without members may have nothing else that needs a header.
    private static bool MayLackHeader(TypeDefinition target)
    {
        return target.IsInterface
            ? HasNoMembers(target)
            : IdentityQuestions.IsPlainClass(target) && !DispatchPlan.HeadedByItself(target);
    }

    private static bool HasNoMembers(TypeDefinition contract)
    {
        return contract.Methods.Count == 0
               && contract.Interfaces.All(
                   above => above.Interface is not TypeDefinition declared || HasNoMembers(declared));
    }

    // A test through an instantiation tests its clone. The clone is a plain class only if the open definition is.
    private static TypeDefinition? TestedType(object? operand)
    {
        return operand switch
        {
            TypeDefinition { GenericParameters.Count: 0 } plain => plain,
            TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition open } } => open,
            _ => null
        };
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
