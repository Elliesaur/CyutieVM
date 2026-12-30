using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Determines the concrete type that one instruction produces.</summary>
internal sealed class ConcreteTypeRule
{
    private readonly Func<FieldDefinition, int?> _fieldOf;
    private readonly MethodDefinition _method;
    private readonly IReadOnlyDictionary<TypeDefinition, TypeShape> _objectShapes;
    private readonly CallResultType _resultOf;

    public ConcreteTypeRule(
        MethodDefinition method,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        CallResultType resultOf,
        Func<FieldDefinition, int?>? fieldOf = null)
    {
        _method = method;
        _objectShapes = objectShapes;
        _resultOf = resultOf;
        _fieldOf = fieldOf ?? (static _ => null);
    }

    /// <summary>Determines whether every write to a field can be seen.</summary>
    public static bool IsTracked(FieldDefinition field)
    {
        if (field.IsStatic || field.DeclaringType is not { IsValueType: false } owner) return false;

        for (TypeDefinition? level = owner; level is not null; level = level.DeclaringType)
            if (level.GenericParameters.Count > 0)
                return false;

        return true;
    }

    public static int? DeclaredTypeOf(FieldDefinition field, IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        return IsTracked(field)
               && field.Signature?.FieldType is TypeDefOrRefSignature { Type: TypeDefinition declared }
               && declared is { IsSealed: true, IsValueType: false, GenericParameters.Count: 0 }
               && !FrameworkTypes.IsDelegateBase(declared.BaseType)
               && objectShapes.TryGetValue(declared, out var shape)
            ? shape.TypeId
            : null;
    }

    public int? ConcreteType(CilInstruction instruction, int? receiver, int? held)
    {
        // The receiver's type is known only for a sealed type. In any other type this may be a derived instance.
        if (!_method.IsStatic && instruction.IsLdarg() && instruction.GetParameterIndex() == 0)
            return _method.DeclaringType is { IsSealed: true } self
                   && _objectShapes.TryGetValue(self, out var own)
                ? own.TypeId
                : null;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Newobj:
                return instruction.Operand is IMethodDescriptor ctor
                       && ctor.DeclaringType is TypeDefinition declaring
                       && _objectShapes.TryGetValue(declaring, out var shape)
                    ? shape.TypeId
                    : null;

            // The receiver is the deepest operand of an instance call.
            case CilCode.Call or CilCode.Callvirt:
                return instruction.Operand is IMethodDescriptor callee
                    ? _resultOf(callee, instruction.OpCode.Code == CilCode.Callvirt, receiver)
                    : null;

            case CilCode.Ldfld:
                return instruction.Operand is FieldDefinition field && IsTracked(field) ? _fieldOf(field) : null;

            default:
                return instruction.IsLdloc() ? held : null;
        }
    }
}
