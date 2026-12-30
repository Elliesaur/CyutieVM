using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Rewrites an exported method's body to call the engine's entry for it.</summary>
internal static class EngineWrapper
{
    /// <summary>
    /// Determines whether every value in a method's signature can be passed through an entry into the engine.
    /// </summary>
    public static bool CanWrap(MethodDefinition method, bool tells = false)
    {
        if (method.Signature is not { } signature) return false;

        if (!signature.ReturnType.IsVoid())
        {
            var resultKey = Classify(signature.ReturnType, true);
            if (resultKey is EntryKey.None || (resultKey is EntryKey.HostObject && !tells)) return false;
        }

        foreach (var parameter in signature.ParameterTypes)
            if (Classify(parameter, false) is EntryKey.None)
                return false;

        return true;
    }

    public static bool CanBeEntry(MethodDefinition method, HostObjectTypes held)
    {
        var tells = held.GetOrdinal is not null;
        if (method is { IsConstructor: true } || method.GenericParameters.Count > 0) return false;
        if (method.DeclaringType is not { GenericParameters.Count: 0 } declaring) return false;
        if (!method.IsStatic && !(tells && held.ContainsClass(declaring))) return false;

        return CanWrap(method, tells);
    }

    /// <summary>
    ///     Determines whether an entry returns a host object. Its trampoline returns that object as a number.
    /// </summary>
    public static bool ReturnsHostObject(MethodDefinition method)
    {
        return method.Signature?.ReturnType is { } returned && Classify(returned, true) is EntryKey.HostObject;
    }

    public static void Rewrite(
        MethodDefinition method, IMethodDescriptor entered, IMethodDescriptor? interns = null,
        IMethodDescriptor? resolves = null)
    {
        var signature = method.Signature
                        ?? throw new NotSupportedException($"{method.FullName} has no signature.");
        var module = method.DeclaringModule
                     ?? throw new NotSupportedException($"{method.FullName} belongs to no module.");
        var takesHeld = !method.IsStatic
                        || signature.ParameterTypes.Any(one => Classify(one, false) is EntryKey.HostObject);
        var returnsHostObject = Classify(signature.ReturnType, true) is EntryKey.HostObject;
        if (!CanWrap(method, resolves is not null) || (takesHeld && interns is null)
                                                    || (returnsHostObject && resolves is null))
            throw new NotSupportedException(
                $"{method.FullName} uses a host object or a value wider than a machine word. This engine declared no "
                + "table to number it by and no entry into an emitted engine can be written for it.");

        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        method.CilMethodBody = body;
        var il = body.Instructions;

        if (!method.IsStatic)
        {
            il.Add(CilOpCodes.Ldarg, method.Parameters.ThisParameter!);
            il.Add(CilOpCodes.Call, interns!);
        }

        for (var at = 0; at < signature.ParameterTypes.Count; at++)
        {
            var declared = signature.ParameterTypes[at];
            il.Add(CilOpCodes.Ldarg, method.Parameters[at]);
            if (Classify(declared, false) is EntryKey.HostObject)
            {
                if (declared.IsValueType) il.Add(CilOpCodes.Box, importer.ImportType(declared.ToTypeDefOrRef()));
                il.Add(CilOpCodes.Call, interns!);
            }
            else
            {
                EmitWiden(il, NumberType(declared));
            }
        }

        il.Add(CilOpCodes.Call, entered);
        if (returnsHostObject)
        {
            var returned = signature.ReturnType;
            il.Add(CilOpCodes.Call, resolves!);
            il.Add(
                returned.IsValueType ? CilOpCodes.Unbox_Any : CilOpCodes.Castclass,
                importer.ImportType(returned.ToTypeDefOrRef()));
        }
        else
        {
            EmitNarrow(il, signature.ReturnType.IsVoid()
                ? ElementType.Void
                : NumberType(signature.ReturnType));
        }

        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
        il.OptimizeMacros();
    }

    // An array is passed as the host's object. The entry's trampoline copies it in on entry and out on return. An array
    // of host-made objects stays the host's and is read in place.
    private static EntryKey Classify(TypeSignature declared, bool isResult)
    {
        if (declared.IsVoid()) return EntryKey.None;
        if (NumberType(declared) is not ElementType.Void) return EntryKey.Number;
        if (ArrayMarshalSynthesis.IsCopiedAtEntry(declared, isResult) || MetadataFacts.IsHostObjectSlot(declared))
            return EntryKey.HostObject;

        return HostObjectTypes.IsPassedAsHostObject(declared) ? EntryKey.HostObject : EntryKey.None;
    }

    private static ElementType NumberType(TypeSignature declared)
    {
        if (declared.ElementType is ElementType.Boolean or ElementType.Char
            or ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
            or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8
            or ElementType.I or ElementType.U or ElementType.R4 or ElementType.R8)
            return declared.ElementType;

        if (!declared.IsValueType || declared.ToTypeDefOrRef() is not { } named) return ElementType.Void;

        named.Resolve((named as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);

        return definition is { IsEnum: true } && definition.GetEnumUnderlyingType() is { } underlying
            ? underlying.ElementType
            : ElementType.Void;
    }

    private static void EmitWiden(CilInstructionCollection il, ElementType element)
    {
        switch (element)
        {
            case ElementType.R4:
                il.Add(CilOpCodes.Conv_R8);
                il.Add(CilOpCodes.Call, Bits(il, true));

                return;
            case ElementType.R8:
                il.Add(CilOpCodes.Call, Bits(il, true));

                return;
            case ElementType.I8:
            case ElementType.U8:
                return;
            case ElementType.I1:
            case ElementType.I2:
            case ElementType.I4:
            case ElementType.I:
                il.Add(CilOpCodes.Conv_I8);

                return;
            default:
                il.Add(CilOpCodes.Conv_U8);

                return;
        }
    }

    private static void EmitNarrow(CilInstructionCollection il, ElementType element)
    {
        switch (element)
        {
            case ElementType.Void:
                il.Add(CilOpCodes.Pop);

                return;
            case ElementType.R4:
                il.Add(CilOpCodes.Call, Bits(il, false));
                il.Add(CilOpCodes.Conv_R4);

                return;
            case ElementType.R8:
                il.Add(CilOpCodes.Call, Bits(il, false));

                return;
            case ElementType.I8:
            case ElementType.U8:
                return;
            case ElementType.Boolean:
                il.Add(CilOpCodes.Ldc_I4_0);
                il.Add(CilOpCodes.Conv_U8);
                il.Add(CilOpCodes.Cgt_Un);

                return;
            case ElementType.I1:
                il.Add(CilOpCodes.Conv_I1);

                return;
            case ElementType.U1:
                il.Add(CilOpCodes.Conv_U1);

                return;
            case ElementType.I2:
                il.Add(CilOpCodes.Conv_I2);

                return;
            case ElementType.Char:
            case ElementType.U2:
                il.Add(CilOpCodes.Conv_U2);

                return;
            case ElementType.I4:
                il.Add(CilOpCodes.Conv_I4);

                return;
            case ElementType.U4:
                il.Add(CilOpCodes.Conv_U4);

                return;
            case ElementType.I:
                il.Add(CilOpCodes.Conv_I);

                return;
            default:
                il.Add(CilOpCodes.Conv_U);

                return;
        }
    }

    private static IMethodDescriptor Bits(CilInstructionCollection il, bool outward)
    {
        var module = il.Owner.Owner?.DeclaringModule
                     ?? throw new NotSupportedException("An entry's body belongs to no module.");

        return module.DefaultImporter.ImportMethod(
            outward
                ? typeof(BitConverter).GetMethod(nameof(BitConverter.DoubleToInt64Bits), [typeof(double)])!
                : typeof(BitConverter).GetMethod(nameof(BitConverter.Int64BitsToDouble), [typeof(long)])!);
    }

    private enum EntryKey
    {
        None,

        Number,

        HostObject
    }
}
