using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Lowers <c>castclass</c>, <c>isinst</c>, <c>unbox.any</c> and <c>box</c>.</summary>
internal sealed class TypeTestRule : ILoweringRule
{
    public string Name => "type-test";

    public IReadOnlyCollection<CilCode> Opcodes { get; } =
        [CilCode.Castclass, CilCode.Isinst, CilCode.Unbox_Any, CilCode.Box];

    public (EClassId Id, Width Width)? Lower(ILoweringContext context, CilInstruction instruction,
        ReadOnlySpan<EClassId> operands, ReadOnlySpan<Width> operandWidths)
    {
        var emitter = context.Core;

        if (instruction.OpCode.Code is CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any
            && instruction.Operand is ITypeDefOrRef root && root.IsTypeOf("System", "Object"))
            return (operands[0], Width.Int64);

        // Boxing a reference leaves it unchanged. This happens in generic bodies instantiated over a class.
        if (instruction.OpCode.Code == CilCode.Box && IsReference(instruction.Operand))
            return (operands[0], Width.Int64);

        if (instruction.OpCode.Code is CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any
            && instruction.Operand is TypeSpecification { Signature: ArrayBaseTypeSignature array })
            throw context.Unsupported(instruction,
                $"A type test against the array type '{array.FullName}' cannot be evaluated because an array this "
                + "program makes stores only its length with no element type to compare and the host cannot read it.");

        // The rewrite proved that this test only sees a delegate or null. It compares the number stored in the
        // delegate.
        if (instruction.OpCode.Code is CilCode.Castclass or CilCode.Isinst
            && DelegateTypeNumbers.TryTested(instruction, out var delegateNumber, out var delegateMixed))
        {
            int? delegateHost = delegateMixed
                                && context.TryFrameworkTypeIndexOf(instruction, out var delegateIndex, out _)
                ? delegateIndex
                : null;

            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitDelegateIsInst(delegateNumber, delegateMixed, delegateHost, operands[0]), Width.Int64)
                : (emitter.EmitDelegateCast(delegateNumber, delegateMixed, delegateHost, operands[0]), Width.Int64);
        }

        if (instruction.OpCode.Code is CilCode.Castclass or CilCode.Isinst && context.IsEngineDelegateTest(instruction))
            throw context.Unsupported(instruction,
                "A delegate this program makes has no type to test and the compile cannot prove this value is a "
                + "delegate. Test it where it is declared as a delegate.");

        // A nullable held as a boxed value or null is already what box produces and unbox.any consumes.
        if (instruction.OpCode.Code is CilCode.Box or CilCode.Unbox_Any
            && instruction.Operand is TypeSpecification { Signature: var boxed } && FrameworkNullables.IsBoxed(boxed))
            return (operands[0], Width.Int64);

        // A host box of one of the program's enums contains its underlying number and is unboxed as that type.
        if (instruction.OpCode.Code == CilCode.Unbox_Any && instruction.Operand is TypeDefinition { IsEnum: true } own
            && context.Core.ReferenceKinds.Of(operands[0]) == ReferenceKind.Handle
            && context.TryUnderlyingIndexOf(own, out var underlying))
            return (emitter.EmitFrameworkUnbox(underlying, operands[0]), Width.Int64);

        // This must run before the shaped type test of the reference arms. A value target's key is the box's own key.
        if (instruction.OpCode.Code == CilCode.Unbox_Any && ValueKeyOf(instruction.Operand) is { } valueKey)
        {
            if (!context.IsOneCellArrayElement(instruction))
                throw context.Unsupported(instruction,
                    "unbox.any of a value type wider than one cell unboxes to a whole struct and this block model "
                    + "cannot hold that in a single value.");
            return (emitter.EmitUnbox(valueKey, operands[0]), Width.Int64);
        }

        // A value type declared here is tested against the key in its box header. Each generic instantiation has its
        // own key.
        if (instruction.OpCode.Code is CilCode.Isinst or CilCode.Castclass
            && ValueKeyOf(instruction.Operand) is { } boxedKey)
            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitIsInst([boxedKey], operands[0]), Width.Int64)
                : (emitter.EmitCast(boxedKey, operands[0]), Width.Int64);

        // The host boxes framework scalars and enums because this compiler creates no key for undeclared types.
        if (instruction.OpCode.Code is CilCode.Box or CilCode.Unbox_Any
            && (CorLibScalars.Of(instruction.Operand as ITypeDefOrRef) is not null
                || instruction.Operand is TypeReference reference && reference.IsEnum())
            && context.TryFrameworkTypeIndexOf(instruction, out var scalarIndex, out _))
            return instruction.OpCode.Code == CilCode.Box
                ? (emitter.EmitFrameworkBox(scalarIndex, operands[0]), Width.Int64)
                : (emitter.EmitFrameworkUnbox(scalarIndex, operands[0]), Width.Int64);

        if (instruction.OpCode.Code is CilCode.Box or CilCode.Unbox_Any
            && HostValueLocals.IsHostValue(instruction.Operand))
            return (context.LowerHostValue(instruction, operands[0]), Width.Int64);

        // When a catch reads the frame, the exception has no header key and its type is tested by the raise's mask.
        if (instruction.OpCode.Code is CilCode.Isinst or CilCode.Castclass
            && emitter.Accepts.CatchReadsFrame
            && context.IsInFlightException(operands[0]))
        {
            if (!context.TryExceptionMaskOf(instruction, out var acceptedMask))
                throw context.Unsupported(instruction,
                    "A type test over the in-flight exception names a type no raise in this program can be matched to. "
                    + "The test could only ever return false.");

            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitExceptionIsInst(acceptedMask, operands[0]), Width.Int64)
                : (emitter.EmitExceptionCast(acceptedMask, operands[0]), Width.Int64);
        }

        var referenceTest = instruction.OpCode.Code is CilCode.Isinst or CilCode.Castclass
                            || (instruction.OpCode.Code == CilCode.Unbox_Any && IsReference(instruction.Operand));

        // The host cannot read an array this machine makes. A test that matches every array of an element is decided at
        // build time for those arrays and by the host for other objects.
        if (referenceTest && context.Core.ReferenceKinds.Of(operands[0]) != ReferenceKind.Handle
                          && MayBeEngineArray(instruction.Operand, context.Core.AllocatedArrays))
        {
            if (ArraysPass(context, instruction) is not { } arraysPass
                || !context.TryHostTypeIndexOf(instruction, out var arrayHostIndex))
                throw context.Unsupported(instruction,
                    $"A type test against '{(instruction.Operand as ITypeDescriptor)?.FullName}' may be applied to an "
                    + "array this program makes. Such an array stores only its length with no element type to compare "
                    + "and the build cannot decide the test for every array that may reach it.");

            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitArrayIsInst(arrayHostIndex, arraysPass, operands[0]), Width.Int64)
                : (emitter.EmitArrayCast(arrayHostIndex, arraysPass, operands[0]), Width.Int64);
        }

        string? frameworkRefusal = null;
        if (referenceTest
            && context.TryFrameworkTypeIndexOf(instruction, out var frameworkIndex, out frameworkRefusal))
            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitFrameworkIsInst(frameworkIndex, operands[0]), Width.Int64)
                : (emitter.EmitFrameworkCast(frameworkIndex, operands[0]), Width.Int64);

        var keyed = context.IsKeyedTest(instruction);

        // The host tests host objects and keys test engine objects. Each rejects the other kind.
        if (referenceTest
            && (context.TryMixedTypeTestOf(instruction, out var hostIndex, out var ownKeys, out _)
                || context.TryHostTypeTestOf(instruction, out hostIndex, out ownKeys)))
            return instruction.OpCode.Code == CilCode.Isinst
                ? (emitter.EmitMixedIsInst(hostIndex, ownKeys, operands[0], keyed), Width.Int64)
                : (emitter.EmitMixedCast(hostIndex, ownKeys, operands[0], keyed), Width.Int64);

        if (!context.TryTypeIdOf(instruction, out var typeId, out var refusal))
        {
            if (context.TryTypeIdsOf(instruction, out var below, out _) && below.Count > 0)
                return instruction.OpCode.Code is CilCode.Isinst
                    ? (emitter.EmitIsInst(below, operands[0], keyed), Width.Int64)
                    : (emitter.EmitCast(below, operands[0], keyed), Width.Int64);

            throw context.Unsupported(instruction,
                "A type test needs a target that has its own unambiguous opaque key but here "
                + (frameworkRefusal ?? refusal ?? "it does not") + ".");
        }

        var core = context.Core;

        return instruction.OpCode.Code switch
        {
            // A reference target makes unbox.any exactly a castclass.
            CilCode.Castclass or CilCode.Unbox_Any =>
                (core.EmitCast(Accepted(context, instruction, typeId), operands[0], keyed), Width.Int64),
            CilCode.Isinst =>
                (core.EmitIsInst(Accepted(context, instruction, typeId), operands[0], keyed), Width.Int64),
            _ => throw context.Unsupported(instruction,
                $"{nameof(TypeTestRule)} was given {instruction.OpCode.Code} but does not claim it.")
        };
    }

    // True for a type satisfied by all arrays or by all arrays of one element type that this program may allocate.
    private static bool MayBeEngineArray(object? target, AllocatedArrays arrays)
    {
        if (target is not ITypeDefOrRef type) return false;

        if (type is TypeSpecification
            {
                Signature: GenericInstanceTypeSignature { TypeArguments: [var element] } listed
            })
            return ArrayMarshalSynthesis.IsListing(listed) && arrays.MayHold(element);

        return (type.IsTypeOf("System", "Array") || type.IsTypeOf("System", "ICloneable")
                || type.IsTypeOf("System.Collections", "IEnumerable")
                || type.IsTypeOf("System.Collections", "ICollection")
                || type.IsTypeOf("System.Collections", "IList")
                || type.IsTypeOf("System.Collections", "IStructuralComparable")
                || type.IsTypeOf("System.Collections", "IStructuralEquatable"))
               && arrays.MayHold(null);
    }

    // Returns the result the test gives for every array that may reach it. It is null if results differ, if an array
    // cannot be traced to its allocation or if an object, box or delegate may also reach the test.
    private static bool? ArraysPass(ILoweringContext context, CilInstruction test)
    {
        if (context.ReachOf(test, 0) is not { } reached || reached.Arrays.Any
            || (reached.Kinds & (ObjectKinds.Own | ObjectKinds.Boxed | ObjectKinds.Delegate)) != 0)
            return null;

        bool? result = null;
        foreach (var element in reached.Arrays.Made)
        {
            if (Satisfies(element, test.Operand) is not { } one || (result is { } other && other != one)) return null;

            result = one;
        }

        return result ?? false;
    }

    // An array satisfies a generic interface over its own element type and not over a different value type. Reference
    // covariance is left undecided.
    private static bool? Satisfies(TypeSignature element, object? target)
    {
        if (target is not TypeSpecification { Signature: GenericInstanceTypeSignature { TypeArguments: [var listed] } })
            return true;
        if (SignatureComparer.Default.Equals(element, listed)) return true;

        return element.IsValueType || listed.IsValueType ? false : null;
    }

    private static int? ValueKeyOf(object? operand)
    {
        return operand is TypeDefinition { IsValueType: true } declared
            ? StructFieldAccess.BoxTypeId(declared)
            : BoxIdentities.Of(operand as ITypeDescriptor);
    }

    private static IReadOnlyList<int> Accepted(
        ILoweringContext context, CilInstruction instruction, int typeId)
    {
        return context.TryTypeIdsOf(instruction, out var accepted, out _) && accepted.Count > 0
            ? accepted
            : [typeId];
    }

    private static bool IsReference(object? operand)
    {
        if (operand is TypeSpecification { Signature: { } signature })
            return signature is not GenericParameterSignature && !signature.IsValueType;
        return operand is ITypeDefOrRef type && type.IsClass();
    }
}
