using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Determines whether a compile may keep the arrays of a one-byte element eight elements to a cell.</summary>
internal static class OneByteArrays
{
    private static readonly HashSet<string> ViewTypes = new(StringComparer.Ordinal)
    {
        "System.Span`1", "System.ReadOnlySpan`1", "System.Memory`1", "System.ReadOnlyMemory`1"
    };

    /// <summary>
    ///     Determines whether no engine body needs the address of one element or may run on a second thread. Storing
    ///     one element rewrites its neighbours in the same cell.
    /// </summary>
    public static bool MayPack(IEnumerable<MethodDefinition> methods)
    {
        foreach (var method in methods)
        {
            if (method.DeclaringType?.Interfaces.Any(one =>
                    one.Interface?.IsTypeOf("System.Runtime.CompilerServices", "IAsyncStateMachine") == true) == true)
                return false;
            if (method.CilMethodBody is not { } body) continue;
            if (body.LocalVariables.Any(local => local.VariableType is PinnedTypeSignature)) return false;
            if (body.Instructions.Any(NeedsAddressOrThread)) return false;
        }

        return true;
    }

    /// <summary>Determines whether an element is an 8 bit scalar or an enum over one.</summary>
    public static bool IsOneByte(ITypeDescriptor? element)
    {
        var named = element switch
        {
            TypeDefOrRefSignature signature => signature.Type,
            ITypeDefOrRef type => type,
            _ => null
        };

        return CorLibScalars.Of(named?.EnumUnderlyingType() ?? element) is { Bits: 8, IsFloat: false };
    }

    private static bool NeedsAddressOrThread(CilInstruction instruction)
    {
        if (instruction.OpCode.Code == CilCode.Ldelema)
            return instruction.Operand is not ITypeDefOrRef element || MayBeOneByte(element.ToTypeSignature(false));

        return instruction.Operand switch
        {
            IMethodDescriptor called => Threads(called.DeclaringType) || Views(called),
            IFieldDescriptor field => Threads(field.DeclaringType),
            ITypeDefOrRef type => Threads(type),
            _ => false
        };
    }

    private static bool Threads(ITypeDescriptor? type)
    {
        return type?.Namespace is { } named
               && (named == "System.Threading" || named.StartsWith("System.Threading.", StringComparison.Ordinal)
                   || type.IsTypeOf("System.Linq", "ParallelEnumerable"));
    }

    // A view of an array refers to its elements by address. An element that is one byte or may become one through a
    // generic body then needs its own cell.
    private static bool Views(IMethodDescriptor called)
    {
        IEnumerable<TypeSignature> mentioned = called switch
        {
            MethodSpecification { Signature: { } instance } specification =>
                instance.TypeArguments.Concat(ArgumentsOf(specification.DeclaringType)),
            _ => ArgumentsOf(called.DeclaringType)
        };

        var viewing = called.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
                          && ViewTypes.Contains(generic.GenericType.FullName)
                      || called.DeclaringType?.IsTypeOf("System", "MemoryExtensions") == true
                      || called.DeclaringType?.IsTypeOf("System.Runtime.InteropServices", "MemoryMarshal") == true
                      || called.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "Unsafe") == true;

        return viewing && mentioned.Any(MayBeOneByte);
    }

    private static IEnumerable<TypeSignature> ArgumentsOf(ITypeDescriptor? type)
    {
        return type is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? instance.TypeArguments
            : [];
    }

    private static bool MayBeOneByte(TypeSignature type)
    {
        return type is GenericParameterSignature || IsOneByte(type);
    }
}
