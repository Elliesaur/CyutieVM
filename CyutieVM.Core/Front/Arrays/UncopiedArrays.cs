using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     Rejects a program that stores an uncopied framework array anywhere but the local it arrives in or merges it with
///     another array.
/// </summary>
internal sealed class UncopiedArrays : IInputRewrite
{
    /// <summary>Determines whether this build copies the arrays framework calls return into the engine.</summary>
    public bool IsEnabled(RewriteContext context)
    {
        return !context.Options.ReadsLevelOutput;
    }

    /// <summary>Throws where a body the engine runs stores, returns or merges such an array.</summary>
    public void Apply(RewriteContext context)
    {
        // A call goes to the host when the copy routines treat it that way. Bodies in this set run on the host.
        var crossing = context.Crossing();
        foreach (var method in context.Module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body && !crossing.Contains(method) && !IsInGenericDefinition(method))
                Check(method, body, crossing);
    }

    // Only the specialized instantiations of a generic definition run. Each is checked separately.
    private static bool IsInGenericDefinition(MethodDefinition method)
    {
        if (method.GenericParameters.Count > 0) return true;

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (type.GenericParameters.Count > 0)
                return true;

        return false;
    }

    private static void Check(MethodDefinition method, CilMethodBody body, IReadOnlySet<MethodDefinition> crossing)
    {
        Dictionary<CilInstruction, string> returned = [];
        foreach (var instruction in body.Instructions)
            if (UncopiedReturn(instruction, crossing) is { } element)
                returned[instruction] = element;

        if (returned.Count == 0) return;

        var stack = LiftedBody.Of(body).Stack;
        var uncopied = new Uncopied(returned, []);

        // A local keeps this kind only while every value stored in it is such an array. Any read of it then counts as
        // the array itself.
        HashSet<CilLocalVariable> otherLocals = [];
        foreach (var instruction in body.Instructions)
        {
            if (!instruction.IsStloc()) continue;

            var local = instruction.GetLocalVariable(body.LocalVariables);
            if (PushedElementType(stack, body, stack.Find(instruction, 0), uncopied) is { } elementType)
                uncopied.Locals[local] = elementType;
            else otherLocals.Add(local);
        }

        foreach (var (local, element) in uncopied.Locals)
            if (otherLocals.Contains(local))
                throw Rejection(method, element);

        foreach (var instruction in body.Instructions)
            if (IsStoreOrReturn(instruction, method)
                && PushedElementType(stack, body, stack.Find(instruction, 0), uncopied) is { } element)
                throw Rejection(method, element);

        // The engine cannot tell which array the next instruction takes after the two arms of a conditional expression
        // merge.
        foreach (var instruction in body.Instructions)
            for (var depth = 0; depth < (stack.Pops(instruction) ?? 0); depth++)
                if (MergedElementType(stack, body, instruction, depth, uncopied) is { } element)
                    throw Rejection(method, element);
    }

    private static NotSupportedException Rejection(MethodDefinition method, string element)
    {
        return new NotSupportedException(
            $"'{method.FullName}' stores an array of '{element}' that a framework call returned in a field, an "
            + "element, a return value or a local or expression that can also hold another array. This build has no "
            + "routine to copy that element type into the engine.");
    }

    private static bool IsStoreOrReturn(CilInstruction instruction, MethodDefinition method)
    {
        return instruction.OpCode.Code switch
        {
            CilCode.Stfld or CilCode.Stsfld or CilCode.Stelem_Ref or CilCode.Stelem or CilCode.Stind_Ref
                or CilCode.Stobj => true,
            CilCode.Ret => method.Signature?.ReturnType.IsVoid() == false,
            _ => false
        };
    }

    private static string? MergedElementType(
        StackProducers stack, CilMethodBody body, CilInstruction consumer, int depth, Uncopied uncopied)
    {
        if (stack.Producers(consumer, depth) is not { Count: > 1 } producers) return null;

        string? element = null;
        var other = false;
        foreach (var producer in producers)
        {
            if (producer.OpCode.Code == CilCode.Ldnull) continue;

            if (PushedElementType(stack, body, producer, uncopied) is { } pushed) element = pushed;
            else other = true;
        }

        return other ? element : null;
    }

    private static string? PushedElementType(
        StackProducers stack, CilMethodBody body, CilInstruction? producer, Uncopied uncopied)
    {
        if (producer?.OpCode.Code == CilCode.Dup) producer = stack.Find(producer, 0);
        if (producer is null) return null;
        if (uncopied.Returned.TryGetValue(producer, out var element)) return element;

        return producer.IsLdloc()
               && uncopied.Locals.TryGetValue(producer.GetLocalVariable(body.LocalVariables), out var elementType)
            ? elementType
            : null;
    }

    // An array of a type only the host creates is read through the host and needs no copy. The engine makes the shared
    // empty run itself.
    private static string? UncopiedReturn(CilInstruction instruction, IReadOnlySet<MethodDefinition> crossing)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || instruction.Operand is not IMethodDescriptor callee
            || (OwnDefinitions.FindMethod(callee) is { } own && !crossing.Contains(own))
            || SharedEmptyRun.MadeByEngine(callee) is not null
            || ArrayMarshalSynthesis.ReturnedArrayType(callee) is not { } returned
            || MetadataFacts.IsHostObjectSlot(returned))
            return null;

        return ArrayMarshalSynthesis.ElementOf(returned) is null ? returned.BaseType.FullName : null;
    }

    private readonly record struct Uncopied(
        IReadOnlyDictionary<CilInstruction, string> Returned, Dictionary<CilLocalVariable, string> Locals);
}
