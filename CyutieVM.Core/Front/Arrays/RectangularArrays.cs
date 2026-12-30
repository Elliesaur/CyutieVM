using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Decides whether the two dimensional arrays of a module can all be replaced by an owned type.</summary>
internal static class RectangularArrays
{
    private static readonly HashSet<string> ArrayMembers =
        ["get_Length", "get_Rank", "GetLength", "GetUpperBound", "GetLowerBound", "Initialize"];
    private static readonly HashSet<string> OwnMembers = [".ctor", "Get", "Set", "Address"];

    /// <summary>Determines whether a signature is a two dimensional array with zero based bounds.</summary>
    public static bool IsGrid(TypeSignature? signature)
    {
        return signature is ArrayTypeSignature { Rank: 2 } array
               && array.Dimensions.All(dimension => dimension.Size is null && dimension.LowerBound is null or 0);
    }

    public static bool Replaceable(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        {
            if (type.Fields.Any(field => field.Signature is { } signature && !Fits(signature.FieldType))) return false;

            foreach (var method in type.Methods)
            {
                if (method.Signature is { } signature
                    && !(Fits(signature.ReturnType) && signature.ParameterTypes.All(Fits)))
                    return false;

                if (method.CilMethodBody is { } body && !BodyFits(body)) return false;
            }
        }

        return true;
    }

    private static bool Fits(TypeSignature? signature)
    {
        switch (signature)
        {
            case ArrayTypeSignature { Rank: 2 } array:
                return IsGrid(array) && !HasParameter(array.BaseType) && Fits(array.BaseType);

            case GenericInstanceTypeSignature generic:
                return generic.TypeArguments.All(Fits);

            case TypeSpecificationSignature wrapper:
                return Fits(wrapper.BaseType);

            default:
                return true;
        }
    }

    private static bool HasParameter(TypeSignature signature)
    {
        return signature switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(HasParameter),
            TypeSpecificationSignature wrapper => HasParameter(wrapper.BaseType),
            _ => false
        };
    }

    private static bool BodyFits(CilMethodBody body)
    {
        if (!body.LocalVariables.All(local => Fits(local.VariableType))) return false;

        var stack = LiftedBody.Of(body).Stack;
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            switch (instruction.Operand)
            {
                case TypeSpecification { Signature: { } signature }:
                    if (!Fits(signature)) return false;
                    if (instruction.OpCode.Code == CilCode.Ldtoken && Mentions(signature)) return false;

                    break;

                case MethodSpecification { Signature: { } generic } when !generic.TypeArguments.All(Fits):
                    return false;
            }

            if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt or CilCode.Newobj
                && instruction.Operand is IMethodDescriptor callee
                && !Passes(stack, at, callee))
                return false;
        }

        return true;
    }

    private static bool Mentions(TypeSignature signature)
    {
        return IsGrid(signature)
               || (signature is GenericInstanceTypeSignature generic && generic.TypeArguments.Any(Mentions))
               || (signature is TypeSpecificationSignature wrapper && Mentions(wrapper.BaseType));
    }

    /// <summary>
    ///     Rewrites every grid literal into a grid built over a literal array of its cells. Both have the same row
    ///     major layout.
    /// </summary>
    public static void ExpandLiterals(ModuleDefinition module)
    {
        foreach (var body in module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>())
        {
            var stack = LiftedBody.Of(body).Stack;
            var literals = Enumerable.Range(0, body.Instructions.Count)
                .Select(at => LiteralAt(stack, at))
                .OfType<Literal>()
                .ToList();
            if (literals.Count == 0) continue;

            foreach (var literal in literals) Expand(module, body, literal);

            body.Instructions.CalculateOffsets();
        }
    }

    private static void Expand(ModuleDefinition module, CilMethodBody body, Literal literal)
    {
        var code = body.Instructions;
        var owner = (TypeSpecification)literal.Made.DeclaringType!;
        var grid = (ArrayTypeSignature)owner.Signature!;
        var corlib = module.CorLibTypeFactory;
        var made = new MemberReference(owner, ".ctor", MethodSignature.CreateInstance(
            corlib.Void, [corlib.Int32, corlib.Int32, new SzArrayTypeSignature(grid.BaseType)]));

        // Reuse the creation instruction for the cell count to keep branches to it ahead of the whole sequence.
        literal.Creation.Become(CilOpCodes.Ldc_I4, literal.Cells);
        code.InsertRange(code.IndexOf(literal.Creation) + 1,
        [
            new CilInstruction(CilOpCodes.Newarr, grid.BaseType.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Ldtoken, literal.Field.Operand),
            new CilInstruction(CilOpCodes.Call, literal.Fill.Operand),
            new CilInstruction(CilOpCodes.Newobj, made)
        ]);
        foreach (var gone in new[] { literal.Copy, literal.Field, literal.Fill })
            gone.Become(CilOpCodes.Nop, null);
    }

    // Matches a grid of constant bounds that is copied and filled from a field's data.
    private static Literal? LiteralAt(StackProducers stack, int at)
    {
        var code = stack.Body.Instructions;
        if (at < 3
            || code[at] is not { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor fill }
            || !RvaFieldInit.IsInitializeArray(fill)
            || code[at - 1].OpCode.Code != CilCode.Ldtoken
            || code[at - 2].OpCode.Code != CilCode.Dup
            || code[at - 3] is not { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made } creation
            || made.DeclaringType is not TypeSpecification { Signature: { } declared }
            || !IsGrid(declared)
            || made.Signature?.ParameterTypes.Count != 2
            || stack.Find(creation, 1) is not { } rows || !rows.IsLdcI4()
            || stack.Find(creation, 0) is not { } columns || !columns.IsLdcI4())
            return null;

        return new Literal(creation, made, code[at - 2], code[at - 1], code[at],
            checked(rows.GetLdcI4Constant() * columns.GetLdcI4Constant()));
    }

    private static bool Passes(StackProducers stack, int at, IMethodDescriptor callee)
    {
        if (LiteralAt(stack, at) is not null) return true;

        var body = stack.Body;
        var instruction = body.Instructions[at];
        var first = callee.Signature is { HasThis: true } && instruction.OpCode.Code != CilCode.Newobj ? 1 : 0;
        var popped = (callee.Signature?.ParameterTypes.Count ?? 0) + first;
        var onArray = callee.DeclaringType is TypeSpecification { Signature: { } declared } && IsGrid(declared);
        var name = callee.Name?.ToString() ?? string.Empty;
        var onFramework = callee.DeclaringType?.IsTypeOf("System", "Array") == true && ArrayMembers.Contains(name);

        for (var depth = 0; depth < popped; depth++)
        {
            var producer = stack.Find(instruction, depth);
            var type = producer is null ? null : StackProducers.TypeOf(producer, body);
            var position = popped - 1 - depth - first;

            if (onFramework && position < 0 && type is null) return false;
            if (!IsGrid(type)) continue;
            if (onFramework && name == "Initialize" && Constructs(((ArrayTypeSignature)type!).BaseType)) return false;

            if (position < 0 && (onFramework || (onArray && OwnMembers.Contains(name))))
                continue;
            if (position >= 0 && callee is MethodDefinition { Signature: { } own }
                              && position < own.ParameterTypes.Count && IsGrid(own.ParameterTypes[position]))
                continue;
            // A framework member with a generic parameter type only stores the argument. Its instantiation refers to
            // the replacement once the grid is replaced.
            if (position >= 0 && callee.Signature?.ParameterTypes[position] is GenericParameterSignature) continue;
            if (position == 0 && CastElement(callee) is { } wanted
                              && SignatureComparer.Default.Equals(wanted, ((ArrayTypeSignature)type!).BaseType))
                continue;

            return false;
        }

        return true;
    }

    // Array.Initialize runs a value type's own constructor of no parameters over every element.
    private static bool Constructs(TypeSignature element)
    {
        return element.IsValueType
               && element.ToTypeDefOrRef().ResolveDefinition() is { } definition
               && definition.Methods.Any(method =>
                   method is { IsConstructor: true, IsStatic: false, Parameters.Count: 0 });
    }

    /// <summary>
    ///     Returns the element type a call of <c>Enumerable.Cast</c> casts to. It is <c>null</c> for any other call.
    /// </summary>
    public static TypeSignature? CastElement(IMethodDescriptor callee)
    {
        return callee is MethodSpecification { Name.Value: "Cast", Signature.TypeArguments: [var wanted] } cast
               && cast.DeclaringType?.IsTypeOf("System.Linq", "Enumerable") == true
            ? wanted
            : null;
    }

    private sealed record Literal(
        CilInstruction Creation, IMethodDescriptor Made, CilInstruction Copy, CilInstruction Field,
        CilInstruction Fill, int Cells);
}
