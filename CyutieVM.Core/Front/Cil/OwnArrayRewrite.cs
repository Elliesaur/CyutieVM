using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Copies lists and sequences into engine arrays of program reference types. The host cannot make or write such
///     arrays.
/// </summary>
internal sealed class OwnArrayRewrite : IInputRewrite
{
    private const string HostName = "OwnArrays";
    private const string ListName = "System.Collections.Generic.List`1";

    private static readonly HashSet<string> Routines = new(StringComparer.Ordinal)
    {
        nameof(OwnArrayRoutines.ToArray), nameof(OwnArrayRoutines.CopyTo), nameof(OwnArrayRoutines.Resized),
        nameof(OwnArrayRoutines.Copy)
    };

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        List<(CilInstruction Call, Copy Copy)> sites = [];
        foreach (var body in module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>())
        foreach (var call in body.Instructions)
            if (CopyOf(module, call) is { } copy)
                sites.Add((call, copy));

        if (sites.Count == 0) return;

        var host = RoutineCloner.Add(module, HostName, typeof(OwnArrayRoutines), Routines);
        foreach (var (call, copy) in sites)
        {
            // A list's member takes the list first.
            var taken = copy.Signature.ParameterTypes.Count + (copy.Listed ? 1 : 0);
            var routine = host.Methods.First(method =>
                method.Name == copy.Name
                && method.Signature?.ParameterTypes.Count == taken
                && TakesList(method) == copy.Listed);
            call.OpCode = CilOpCodes.Call;
            call.Operand = routine.MakeGenericInstanceMethod([copy.Element]);
        }
    }

    private static Copy? CopyOf(ModuleDefinition module, CilInstruction call)
    {
        var copy = call switch
        {
            {
                OpCode.Code: CilCode.Call or CilCode.Callvirt,
                Operand: MemberReference
                {
                    Name.Value: "ToArray" or "CopyTo",
                    Parent: TypeSpecification
                    {
                        Signature: GenericInstanceTypeSignature { TypeArguments: [var element] } list
                    },
                    Signature: MethodSignature { HasThis: true } signature
                } member
            } when list.GenericType.FullName == ListName => new Copy(member.Name, signature, element, true),
            {
                OpCode.Code: CilCode.Call,
                Operand: MethodSpecification
                {
                    Method: MemberReference
                    {
                        Name.Value: "ToArray", DeclaringType: { } declaring,
                        Signature: MethodSignature { ParameterTypes.Count: 1 } signature
                    } member,
                    Signature.TypeArguments: [var element]
                }
            } when declaring.IsTypeOf("System.Linq", "Enumerable") => new Copy(member.Name, signature, element, false),
            _ => null
        };

        return copy is not null && IsDeclaredReference(module, copy.Element)
                                && (copy.Listed || !IsCollected(module, copy.Element))
            ? copy
            : null;
    }

    // The routine enumerates and a program class may implement CopyTo differently. Such programs keep the framework's
    // copy.
    private static bool IsCollected(ModuleDefinition module, TypeSignature element)
    {
        return module.GetAllTypes().SelectMany(type => type.Interfaces).Any(implemented =>
            implemented.Interface is TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { TypeArguments: [var collected] } collection
            }
            && collection.GenericType.IsTypeOf("System.Collections.Generic", "ICollection`1")
            && SignatureComparer.Default.Equals(collected, element));
    }

    private static bool TakesList(MethodDefinition routine)
    {
        return routine.Signature?.ParameterTypes is
            [GenericInstanceTypeSignature { GenericType.FullName: ListName }, ..];
    }

    private static bool IsDeclaredReference(ModuleDefinition module, TypeSignature element)
    {
        var declared = element switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition definition } => definition,
            GenericInstanceTypeSignature { GenericType: TypeDefinition definition } => definition,
            _ => null
        };

        return declared is { IsValueType: false, IsDelegate: false }
               && ReferenceEquals(declared.DeclaringModule, module);
    }

    private sealed record Copy(Utf8String? Name, MethodSignature Signature, TypeSignature Element, bool Listed);
}
