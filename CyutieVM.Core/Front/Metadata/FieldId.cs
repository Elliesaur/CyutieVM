using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Metadata;

/// <summary>Identifies the field a CIL field instruction targets.</summary>
internal readonly struct FieldId : IEquatable<FieldId>
{
    private readonly TypeDefinition? _declaringType;
    private readonly string? _name;

    private FieldId(TypeDefinition? declaringType, string? name)
    {
        _declaringType = declaringType;
        _name = name;
    }

    public static bool TryFromOperand(CilInstruction instruction, out FieldId field)
    {
        if (instruction.Operand is not IFieldDescriptor descriptor)
        {
            field = default;
            return false;
        }

        field = new FieldId(descriptor.DeclaringType as TypeDefinition, descriptor.Name);
        return true;
    }

    public bool Equals(FieldId other)
    {
        if (_name != other._name) return false;
        return _declaringType is not null
               && other._declaringType is not null
               && ReferenceEquals(_declaringType, other._declaringType);
    }

    public override bool Equals(object? obj)
    {
        return obj is FieldId other && Equals(other);
    }

    public override int GetHashCode()
    {
        return _name?.GetHashCode(StringComparison.Ordinal) ?? 0;
    }

    public static bool operator ==(FieldId left, FieldId right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(FieldId left, FieldId right)
    {
        return !left.Equals(right);
    }
}
