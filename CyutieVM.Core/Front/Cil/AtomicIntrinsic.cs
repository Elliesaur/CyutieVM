using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Recognizes a memory barrier and an atomic read, write or exchange on a location passed to the call.
/// </summary>
internal static class AtomicIntrinsic
{
    private const string Volatile = "System.Threading.Volatile";
    private const string Interlocked = "System.Threading.Interlocked";

    /// <summary>
    ///     Returns the member name of the atomic operation a call performs. Other calls give <c>null</c>.
    /// </summary>
    public static string? OperationOf(IMethodDescriptor? callee)
    {
        if (callee?.DeclaringType?.FullName is not ({ } declared and (Volatile or Interlocked))) return null;
        if (declared == Interlocked && callee.Name?.ToString() == "MemoryBarrier"
                                    && callee.Signature is { HasThis: false, ParameterTypes.Count: 0 })
            return "Barrier";
        if (callee.Signature is not { HasThis: false, ParameterTypes: [ByReferenceTypeSignature location, ..] } signature)
            return null;
        if (!IsWordLocation(callee, location)) return null;

        return (declared, callee.Name?.ToString(), signature.ParameterTypes.Count) switch
        {
            (Volatile, "Read", 1) => "Read",
            (Volatile, "Write", 2) => "Write",
            (Interlocked, "Exchange", 2) => "Exchange",
            (Interlocked, "CompareExchange", 3) => "CompareExchange",
            (Interlocked, "Add", 2) => "Add",
            (Interlocked, "Increment", 1) => "Increment",
            (Interlocked, "Decrement", 1) => "Decrement",
            _ => null
        };
    }

    private static bool IsWordLocation(IMethodDescriptor callee, ByReferenceTypeSignature location)
    {
        if (CorLibScalars.Of(location.BaseType) is { IsNumber: true, IsFloat: false, IsNative: false, Bits: >= 32 })
            return true;

        return callee is MethodSpecification { Signature: { } generic }
               && generic.TypeArguments.Count == 1
               && location.BaseType is GenericParameterSignature { ParameterType: GenericParameterType.Method, Index: 0 }
               && PassedDelegates.IsDelegate(generic.TypeArguments[0]);
    }
}
