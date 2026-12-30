using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Structs;

internal static partial class StructFieldAccess
{
    public static bool IsShapedSlotType(TypeSignature? type)
    {
        if (type is null) return false;

        return StructTypeOf(type) is not null || NullableShape.WrappedTypeOf(type) is not null;
    }

    public static int? ShapedSlotCells(TypeSignature? type)
    {
        if (type is null) return null;
        if (StructTypeOf(type) is { } definition) return StructShape.FromTypeDefinitionRecursive(definition).Size;

        return NullableShape.WrappedTypeOf(type) is { } wrapped ? NullableShape.Of(wrapped).Size : null;
    }

    public static TypeDefinition? StructTypeOf(TypeSignature type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition typeDef }
               && typeDef is { IsValueType: true, IsEnum: false }
            ? typeDef
            : null;
    }

    public static Instantiation? GenericStructInstantiationOf(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature { GenericType: TypeDefinition openDef } gi && openDef.IsValueType
            ? new Instantiation(openDef, [.. gi.TypeArguments])
            : null;
    }

    public static TypeDefinition? ByRefStructTypeOf(TypeSignature type)
    {
        return type is ByReferenceTypeSignature { BaseType: TypeDefOrRefSignature { Type: TypeDefinition typeDef } } &&
               typeDef.IsValueType
            ? typeDef
            : null;
    }

    public static TypeDefinition? ReceiverStructType(object receiver)
    {
        return receiver switch
        {
            CilLocalVariable local => StructTypeOf(local.VariableType),
            Parameter parameter => StructTypeOf(parameter.ParameterType) ?? ByRefStructTypeOf(parameter.ParameterType),
            _ => null
        };
    }

    /// <summary>Returns null for a nested operand and otherwise the <see cref="StructField" /> it names.</summary>
    public static StructField? FieldOf(StructShape shape, CilInstruction ins)
    {
        return ins.Operand is IFieldDescriptor field
            ? shape.Fields.FirstOrDefault(f => f.Nested is null && f.Name == field.Name!.ToString())
            : null;
    }

    public static StructField? AnyFieldOf(StructShape shape, CilInstruction ins)
    {
        return ins.Operand is IFieldDescriptor field
            ? shape.Fields.FirstOrDefault(f => f.Name == field.Name!.ToString())
            : null;
    }

    /// <summary>Enumerates the leaf fields of <paramref name="shape" /> in declaration order.</summary>
    public static IEnumerable<LeafField> LeafFields(StructShape shape)
    {
        return LeafFields(shape, "", 0);
    }

    private static IEnumerable<LeafField> LeafFields(StructShape shape, string pathPrefix, int baseOffset)
    {
        // Every consumer indexes this enumeration. A union must give one leaf per cell or later leaves would shift.
        var seen = new HashSet<int>();
        foreach (var field in shape.Fields)
        {
            if (!seen.Add(field.Offset)) continue;

            var name = CellKeyOf(shape, field);
            var path = pathPrefix.Length == 0 ? name : $"{pathPrefix}.{name}";
            if (field.Nested is { } nested)
                foreach (var leaf in LeafFields(nested, path, baseOffset + field.Offset))
                    yield return leaf;
            else
                yield return new LeafField(path, field.Width, baseOffset + field.Offset);
        }
    }

    public static int LeafFieldIndex(StructShape shape, string dottedPath)
    {
        var i = 0;
        foreach (var leaf in LeafFields(shape))
        {
            if (leaf.Path == dottedPath) return i;
            i++;
        }

        return -1;
    }

    public static int BoxTypeId(TypeDefinition type)
    {
        return -(1 + type.MetadataToken.ToInt32());
    }

    public static TypeDefinition? StructCtorTypeOf(IMethodDescriptor callee)
    {
        return callee is MethodDefinition { IsConstructor: true, IsStatic: false } ctorDef
               && ctorDef.DeclaringType is { IsValueType: true } declaring
            ? declaring
            : null;
    }

    public static bool TryTrivialPositionalCtor(
        MethodDefinition ctor, StructShape shape, out IReadOnlyList<StructCtorStore>? stores)
    {
        stores = null;
        if (ctor.CilMethodBody is not { } body) return false;

        List<CilInstruction> instructions = [.. body.Instructions.Where(i => i.OpCode.Code != CilCode.Nop)];
        if (instructions.Count == 0 || instructions[^1].OpCode.Code != CilCode.Ret) return false;

        var read = new List<StructCtorStore>();
        var i = 0;
        while (i < instructions.Count - 1)
        {
            if (!instructions[i].IsLdarg() || instructions[i].GetParameterIndex() != 0) return false;
            i++;
            if (i >= instructions.Count - 1) return false;

            // `: this()` zeroes the struct first and later stores override it.
            if (instructions[i].OpCode.Code == CilCode.Initobj
                && OwnDefinitions.FindType(instructions[i].Operand as ITypeDefOrRef) is { } zeroed
                && ReferenceEquals(zeroed, ctor.DeclaringType))
            {
                read.AddRange(shape.Fields.Where(field => field.Nested is null)
                    .Select(field => new StructCtorStore(field, -1, true)));
                i++;
                continue;
            }

            int argIndex;
            bool isZero;
            if (instructions[i].IsLdarg() && instructions[i].GetParameterIndex() != 0)
            {
                argIndex = instructions[i].GetParameterIndex();
                isZero = false;
                i++;
            }
            else if (IsZeroPush(instructions[i]))
            {
                argIndex = -1;
                isZero = true;
                i++;
                // A conversion of zero is zero in every representation.
                while (i < instructions.Count - 1 && IsConversion(instructions[i])) i++;
            }
            else
            {
                return false;
            }

            if (i >= instructions.Count - 1 || instructions[i].OpCode.Code != CilCode.Stfld) return false;
            if (AnyFieldOf(shape, instructions[i]) is not { } field) return false;
            read.Add(new StructCtorStore(field, argIndex, isZero));
            i++;
        }

        // The count is by cell to allow unions.
        var written = new HashSet<int>(read.Select(store => store.Field.Offset));
        if (written.Count != shape.Fields.Select(f => f.Offset).Distinct().Count()) return false;

        stores = read;
        return true;
    }

    public static string CellKeyOf(StructShape shape, StructField field)
    {
        for (var i = 0; i < shape.Fields.Count; i++)
            if (shape.Fields[i].Offset == field.Offset && shape.Fields[i].Nested is null)
                return shape.Fields[i].Name;

        return field.Name;
    }

    /// <summary>Gets the last store to <paramref name="field" />'s cell.</summary>
    public static StructCtorStore? LastStoreTo(IReadOnlyList<StructCtorStore> stores, StructField field)
    {
        StructCtorStore? found = null;
        for (var i = 0; i < stores.Count; i++)
            if (stores[i].Field.Offset == field.Offset)
                found = stores[i];

        return found;
    }

    private static bool IsZeroPush(CilInstruction ins)
    {
        if (ins.IsLdcI4()) return ins.GetLdcI4Constant() == 0;

        return ins.OpCode.Code switch
        {
            CilCode.Ldnull => true,
            CilCode.Ldc_I8 => ins.Operand is long l && l == 0,
            CilCode.Ldc_R4 => ins.Operand is float f && f == 0,
            CilCode.Ldc_R8 => ins.Operand is double d && d == 0,
            _ => false
        };
    }

    private static bool IsConversion(CilInstruction ins)
    {
        return ins.OpCode.Code
            is CilCode.Conv_I or CilCode.Conv_I1 or CilCode.Conv_I2 or CilCode.Conv_I4 or CilCode.Conv_I8
            or CilCode.Conv_U or CilCode.Conv_U1 or CilCode.Conv_U2 or CilCode.Conv_U4 or CilCode.Conv_U8
            or CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un;
    }

    public static bool StructReturnNeedsBuffer(TypeSignature? returnType)
    {
        if (returnType is null || StructTypeOf(returnType) is not { } returned) return false;

        try
        {
            return StructShape.FromTypeDefinitionRecursive(returned).Size > 1;
        }
        catch (UnsupportedIlException)
        {
            return true;
        }
    }

    public static void ComputeFlatArgumentLayout(
        IReadOnlyList<int> fieldCountsByPhysicalIndex, out int[] flatStart, out int flatTotal)
    {
        flatStart = new int[fieldCountsByPhysicalIndex.Count];
        var cursor = 0;
        for (var i = 0; i < fieldCountsByPhysicalIndex.Count; i++)
        {
            flatStart[i] = cursor;
            cursor += fieldCountsByPhysicalIndex[i];
        }

        flatTotal = cursor;
    }

    private static TypeDefinition? StructTypeOfBoundReceiver(object receiver)
    {
        return receiver switch
        {
            CilLocalVariable local => StructTypeOf(local.VariableType),
            Parameter parameter => StructTypeOf(parameter.ParameterType),
            _ => null
        };
    }

    private static bool HasOverlap(TypeDefinition type, Dictionary<TypeDefinition, bool> memo)
    {
        if (memo.TryGetValue(type, out var known)) return known;
        bool overlaps;
        try
        {
            overlaps = StructShape.FromTypeDefinitionRecursive(type).HasOverlappingFields;
        }
        catch (UnsupportedIlException)
        {
            overlaps = false;
        }

        memo[type] = overlaps;
        return overlaps;
    }

    public readonly record struct LeafField(string Path, Width Width, int Offset);
}
