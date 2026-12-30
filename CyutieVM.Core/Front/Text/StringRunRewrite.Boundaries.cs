using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Text;

// Only program code that declares a string can take a run. Every other place is a boundary the rewrite converts at or
// declines.
internal sealed partial class StringRunRewrite
{
    private enum Reception
    {
        Run,
        Text,
        Refused
    }

    // Returns the instructions whose string is used as another type and must be a host string. Returns null if one
    // cannot be converted.
    private static IReadOnlySet<CilInstruction>? Widened(CilMethodBody body, IReadOnlyList<TypeDefinition> own)
    {
        var stack = StackProducers.For(body);
        HashSet<CilInstruction> widened = new(ReferenceEqualityComparer.Instance);
        foreach (var instruction in body.Instructions)
        {
            if (InstantiatesOverStrings(instruction)) return null;
            if (!IsString(stack.TypeOf(instruction))) continue;

            switch (ReceptionOf(stack, instruction, own))
            {
                case Reception.Text:
                    widened.Add(instruction);

                    break;
                case Reception.Refused:
                    return null;
                default:
                    break;
            }
        }

        return widened;
    }

    // A value is converted once where it is made and every place it reaches must receive it the same way.
    private static Reception ReceptionOf(
        StackProducers stack, CilInstruction producer, IReadOnlyList<TypeDefinition> own)
    {
        if (stack.Consumers(producer) is not { } uses) return Reception.Refused;

        var received = uses.Select(use => ReceptionAt(stack, use, own)).Distinct().ToList();

        return received switch
        {
            [] => Reception.Run,
            [var alike] => alike,
            _ => Reception.Refused
        };
    }

    private static Reception ReceptionAt(StackProducers stack, StackUse use, IReadOnlyList<TypeDefinition> own)
    {
        var consumer = use.Instruction;
        var body = stack.Body;
        if (consumer.IsStloc()) return Holding(consumer.GetLocalVariable(body.LocalVariables).VariableType);
        if (consumer.IsStarg())
            return body.Owner is { } owner
                ? Holding(consumer.GetParameter(owner.Parameters).ParameterType)
                : Reception.Refused;

        switch (consumer.OpCode.Code)
        {
            case CilCode.Dup:
                return ReceptionOf(stack, consumer, own);

            case CilCode.Pop or CilCode.Brtrue or CilCode.Brtrue_S or CilCode.Brfalse or CilCode.Brfalse_S:
                return Reception.Run;

            case CilCode.Ret:
                return body.Owner is { Signature: { } signature } ? Holding(signature.ReturnType) : Reception.Refused;

            case CilCode.Stfld or CilCode.Stsfld when use.Depth == 0
                                                       && consumer.Operand is IFieldDescriptor { Signature: { } field }:
                return Holding(field.FieldType);

            case CilCode.Stelem_Ref when use.Depth == 0:
                return stack.Find(consumer, 2) is { } array
                       && stack.TypeOf(array) is SzArrayTypeSignature { BaseType: var held }
                    ? Holding(held)
                    : Reception.Refused;

            case CilCode.Stelem when use.Depth == 0 && consumer.Operand is ITypeDefOrRef element:
                return Holding(element.ToTypeSignature(element is TypeDefinition { IsValueType: true }));

            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when consumer.Operand is IMethodDescriptor called:
                return ReceptionInCall(called, consumer.OpCode.Code == CilCode.Newobj, use.Depth, own);

            case CilCode.Castclass or CilCode.Isinst or CilCode.Box:
                return Reception.Text;

            // Other uses such as reference comparison read the string's identity. A run does not keep it.
            default:
                return Reception.Refused;
        }
    }

    // A host member read as runs or behind a shim takes a run in each string slot.
    private static Reception ReceptionInCall(
        IMethodDescriptor called, bool constructs, int depth, IReadOnlyList<TypeDefinition> own)
    {
        if (called.Signature is not { } signature) return Reception.Refused;

        var at = signature.ParameterTypes.Count - 1 - depth;
        var receiver = at == -1 && signature.HasThis && !constructs;
        if (at < 0 && !receiver) return Reception.Refused;

        if (IsOwn(called, own))
            return receiver ? Reception.Refused : Holding(signature.ParameterTypes[at]);

        if (Named(called) is null && !PassesString(called)) return Reception.Text;
        if (receiver) return Received(called) ? Reception.Run : Reception.Text;

        return Holding(signature.ParameterTypes[at]);
    }

    private static Reception Holding(TypeSignature type)
    {
        return IsStringLike(type) ? Reception.Run : Reception.Text;
    }

    // Nothing retypes the type parameters of a generic member instantiated over strings.
    private static bool InstantiatesOverStrings(CilInstruction instruction)
    {
        return instruction.Operand switch
        {
            MethodSpecification { Signature: { } instantiation } specification =>
                instantiation.TypeArguments.Any(IsStringLike) || IsInstanceOverStrings(specification.DeclaringType),
            IMemberDescriptor member => IsInstanceOverStrings(member.DeclaringType),
            _ => false
        };
    }

    private static bool IsInstanceOverStrings(ITypeDescriptor? type)
    {
        return type is TypeSpecification { Signature: { } signature } && IsStringLike(signature);
    }

    // A method filling a host type's slot keeps the signature with the string that the host calls it by.
    private static bool FillsHostSlot(MethodDefinition method, IReadOnlyList<TypeDefinition> own)
    {
        if (!method.IsVirtual || method.Signature is not { } signature || method.DeclaringType is not { } declaring)
            return false;
        if (!IsStringLike(signature.ReturnType) && !signature.ParameterTypes.Any(IsStringLike)) return false;

        if (declaring.MethodImplementations.Any(implemented => ReferenceEquals(implemented.Body, method)
                                                                && !IsOwnType(implemented.Declaration?.DeclaringType,
                                                                    own)))
            return true;

        for (TypeDefinition? level = declaring; level is not null; level = level.BaseType as TypeDefinition)
        {
            if (!own.Contains(level)) break;
            if (level.Interfaces.Any(implemented => !IsOwnType(implemented.Interface, own)
                                                    && DeclaresSlot(implemented.Interface, method)))
                return true;
        }

        if (method.IsNewSlot) return false;

        for (var above = declaring.BaseType; above is not null;)
        {
            if (!IsOwnType(above, own)) return DeclaresSlot(above, method);

            var level = (TypeDefinition)above;
            if (level.Methods.Any(slot => IsSameSlot(slot, method))) return false;

            above = level.BaseType;
        }

        return false;
    }

    // A host type the build cannot read counts as declaring the slot.
    private static bool DeclaresSlot(ITypeDefOrRef? host, MethodDefinition method)
    {
        if (host?.ResolveDefinition() is not { } definition) return true;

        for (var level = definition; level is not null; level = level.BaseType?.ResolveDefinition())
            if (level.Methods.Any(slot => IsSameSlot(slot, method)))
                return true;

        return false;
    }

    private static bool IsSameSlot(MethodDefinition slot, MethodDefinition method)
    {
        return slot.IsVirtual && slot.Name == method.Name && slot.Parameters.Count == method.Parameters.Count;
    }

    private static bool IsOwn(IMethodDescriptor called, IReadOnlyList<TypeDefinition> own)
    {
        return called.DeclaringType is TypeDefinition declaring && own.Contains(declaring);
    }

    private static bool IsOwnType(ITypeDefOrRef? type, IReadOnlyList<TypeDefinition> own)
    {
        return type is TypeDefinition definition && own.Contains(definition);
    }
}
