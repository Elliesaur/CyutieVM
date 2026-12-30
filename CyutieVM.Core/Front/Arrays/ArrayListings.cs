using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     Finds where a body passes on an array of references the engine may have made as one of the framework's list
///     interfaces over its element.
/// </summary>
internal static class ArrayListings
{
    /// <summary>Determines whether a body may pass an array on as such a list without reading its flow.</summary>
    public static bool MayHold(CilMethodBody body)
    {
        return body.Instructions.Any(instruction => Taken(body, instruction).Count > 0);
    }

    public static IEnumerable<Conversion> In(LiftedBody lifted)
    {
        var body = lifted.Body;
        var stack = lifted.Stack;
        foreach (var consumer in body.Instructions)
        foreach (var (depth, element) in Taken(body, consumer))
        foreach (var producer in stack.Producers(consumer, depth) ?? [])
        {
            // A dup's copy is the value it read.
            var made = producer.OpCode.Code == CilCode.Dup ? stack.Find(consumer, depth) : producer;
            if (made is not null
                && StackProducers.TypeOf(made, body) is SzArrayTypeSignature array
                && !array.BaseType.IsValueType
                && !IsHostResult(stack, body, made))
                yield return new Conversion(producer, array, element, consumer, depth);
        }
    }

    private static List<(int Depth, TypeSignature Element)> Taken(CilMethodBody body, CilInstruction instruction)
    {
        List<(int, TypeSignature)> taken = [];
        switch (instruction.OpCode.Code)
        {
            // The framework may keep a list and read it later. It must get the array itself. Elements without an entry
            // are left for the lowering to refuse.
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj
                when instruction.Operand is IMethodDescriptor { Signature: { } signature } callee:
                var context = GenericContext.FromMethod(callee);
                var framework = OwnDefinitions.FindMethod(callee) is null;
                for (var at = 0; at < signature.ParameterTypes.Count; at++)
                    if (ElementOf(signature.ParameterTypes[at].InstantiateGenericTypes(context)) is { } element
                        && (!framework
                            || ArrayMarshalSynthesis.IsCopiedAtEntry(new SzArrayTypeSignature(element), false)))
                        taken.Add((signature.ParameterTypes.Count - 1 - at, element));

                if (instruction.OpCode.Code == CilCode.Callvirt && signature.HasThis
                                                                && callee.DeclaringType is TypeSpecification
                                                                {
                                                                    Signature: { } declaring
                                                                }
                                                                && ElementOf(declaring) is { } receiver)
                    taken.Add((signature.ParameterTypes.Count, receiver));
                break;

            case CilCode.Stfld or CilCode.Stsfld
                when instruction.Operand is IFieldDescriptor { Signature.FieldType: var field }
                     && ElementOf(field) is { } element:
                taken.Add((0, element));
                break;

            case CilCode.Ret when ElementOf(body.Owner?.Signature?.ReturnType) is { } element:
                taken.Add((0, element));
                break;

            default:
                var stored = instruction.IsStloc()
                    ? instruction.GetLocalVariable(body.LocalVariables).VariableType
                    : instruction.IsStarg() && body.Owner is { } owner
                        ? instruction.GetParameter(owner.Parameters).ParameterType
                        : null;
                if (ElementOf(stored) is { } kept) taken.Add((0, kept));
                break;
        }

        return taken;
    }

    private static TypeSignature? ElementOf(TypeSignature? declared)
    {
        return declared is GenericInstanceTypeSignature { TypeArguments: [{ IsValueType: false } element] } listed
               && ArrayMarshalSynthesis.IsListing(listed)
            ? element
            : null;
    }

    // An array that a framework call returned belongs to the host. The engine reads it through the host.
    private static bool IsHostResult(StackProducers stack, CilMethodBody body, CilInstruction producer)
    {
        if (IsFrameworkResult(producer)) return true;
        if (!producer.IsLdloc()) return false;

        var local = producer.GetLocalVariable(body.LocalVariables);

        return body.Instructions.Any(store => store.IsStloc()
                                              && store.GetLocalVariable(body.LocalVariables) == local
                                              && stack.Find(store, 0) is { } stored
                                              && IsFrameworkResult(stored));
    }

    // The shared empty run is excluded because the engine creates it.
    private static bool IsFrameworkResult(CilInstruction producer)
    {
        return producer is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && OwnDefinitions.FindMethod(callee) is null
               && SharedEmptyRun.MadeByEngine(callee) is null;
    }

    internal sealed record Conversion(
        CilInstruction Producer, SzArrayTypeSignature Array, TypeSignature Element, CilInstruction Consumer, int Depth);
}
