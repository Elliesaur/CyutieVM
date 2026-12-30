using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using Echo.Ast;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Recognizes <c>typeof(T)</c> and type equality sites for both lift drivers.</summary>
internal static class ReflectionSiteLowering
{
    private static readonly CaptureGroup<CilInstruction> TypeToken = new("token");
    private static readonly CaptureGroup<CilInstruction> FromHandle = new("from handle");

    // csc writes the two instructions of `typeof(T)` next to each other.
    private static readonly Pattern<Expression<CilInstruction>> OwnTypeofShape = ExpressionPattern
        .Instruction(new CilInstructionPattern(
            operand => operand is IMethodDescriptor callee && IsGetTypeFromHandle(callee), CilCode.Call))
        .WithArguments(ExpressionPattern
            .Instruction(new CilInstructionPattern(operand => operand is TypeDefinition, CilCode.Ldtoken))
            .CaptureInstruction(TypeToken))
        .CaptureInstruction(FromHandle);

    public static bool IsGetTypeFromHandle(IMethodDescriptor callee)
    {
        return callee.Name == "GetTypeFromHandle" && callee.DeclaringType?.IsTypeOf("System", "Type") == true;
    }

    /// <summary>
    ///     Returns the module type and the making instructions when the value <paramref name="depth" /> places below
    ///     the top is its <c>typeof</c>.
    /// </summary>
    public static (TypeDefinition Type, CilInstruction[] Making)? OwnTypeof(
        LiftedBody view, CilInstruction consumer, int depth)
    {
        if (view.Match(OwnTypeofShape, consumer, depth) is not { IsSuccess: true } match) return null;

        var token = match.GetCaptures(TypeToken)[0];

        return ((TypeDefinition)token.Operand!, [token, match.GetCaptures(FromHandle)[0]]);
    }

    public static bool IsObjectGetType(IMethodDescriptor callee)
    {
        return callee.Name == "GetType" && callee.DeclaringType?.IsTypeOf("System", "Object") == true
                                        && callee.Signature?.ParameterTypes.Count == 0;
    }

    /// <summary>
    ///     Determines whether <paramref name="callee" /> is <c>System.Type::op_Equality</c> or <c>op_Inequality</c>.
    /// </summary>
    public static bool TryTypeEqualityKind(IMethodDescriptor callee, out bool negate)
    {
        var name = callee.Name?.ToString();
        negate = name == "op_Inequality";
        return callee.DeclaringType?.IsTypeOf("System", "Type") == true && (name == "op_Equality" || name == "op_Inequality");
    }

    /// <summary>Computes the constant type id of a <c>typeof(T)</c>.</summary>
    public static int? TypeofTypeId(object? ldtokenOperand, IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        return ldtokenOperand switch
        {
            TypeDefinition td when objectShapes.TryGetValue(td, out var shape) => shape.TypeId,
            TypeDefinition td => unchecked((int)td.MetadataToken.ToUInt32()),
            TypeReference tr => StableNameHash(tr.FullName),
            _ => null
        };
    }

    private static int StableNameHash(string? fullName)
    {
        return string.IsNullOrEmpty(fullName) ? 0 : unchecked((int)SeededRandom.Hash(0, fullName));
    }

    /// <summary>Determines whether the target of an <c>initobj</c> occupies a single cell.</summary>
    public static bool IsSingleCellDefaultTarget(TypeReference typeRef)
    {
        return IsOneCell(typeRef);
    }

    public static bool IsReferenceDefaultTarget(object? operand)
    {
        return operand switch
        {
            TypeDefinition { IsValueType: false } => true,
            TypeSpecification { Signature: GenericInstanceTypeSignature { IsValueType: false } } => true,
            TypeSpecification { Signature: ArrayBaseTypeSignature } => true,
            _ => false
        };
    }

    public static bool IsOneCellArrayElementType(TypeReference typeRef)
    {
        return IsOneCell(typeRef);
    }

    // A boxed framework value takes one cell with its handle.
    private static bool IsOneCell(TypeReference type)
    {
        return CorLibScalars.Of(type) is not null
               || type.ResolveDefinition() is { IsValueType: false } or { IsEnum: true }
               || HostValueLocals.IsHostValue(type);
    }
}
