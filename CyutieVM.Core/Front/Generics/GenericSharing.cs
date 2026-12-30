using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Decides whether a generic instantiation must specialize or may share the open generic's shape.</summary>
internal static class GenericSharing
{
    public static bool Specializes(Instantiation instantiation)
    {
        // A value type argument needs its own width tracking and its slot is no longer a uniform reference cell.
        foreach (var typeArg in instantiation.TypeArgs)
            if (typeArg.IsValueType)
                return true;

        if (instantiation.Def is not TypeDefinition openType) return true;

        if (openType.IsValueType) return true;

        // The nested types of a class share or specialize together with it.
        return GenericTypeSpecializer.FamilyOf(openType).Any(SpecializesAlone);
    }

    private static bool SpecializesAlone(TypeDefinition openType)
    {
        if (openType.IsValueType) return false;

        // Only the type's own methods are scanned and base fields are not folded into its shape. A type with another
        // reference base must specialize. A null BaseType is allowed.
        if (openType.BaseType is { } baseType && !baseType.IsTypeOf("System", "Object"))
            return true;

        // The CLR gives each instantiation its own static storage.
        if (openType.Fields.Any(f => f.IsStatic))
            return true;

        return HasTypeDependentSite(openType);
    }

    private static bool HasTypeDependentSite(TypeDefinition openType)
    {
        foreach (var method in openType.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            // A catch clause's handler type is not an instruction operand.
            foreach (var handler in body.ExceptionHandlers)
                if (handler.ExceptionType is TypeSpecification { Signature: { } ehSig }
                    && ReferencesOwnTypeParameter(ehSig, openType))
                    return true;

            foreach (var ins in body.Instructions)
                switch (ins.Operand)
                {
                    // ldtoken, newarr, initobj, box, unbox, castclass and isinst take a TypeSpecification when they
                    // refer to a parameter.
                    case TypeSpecification { Signature: { } sig }:
                        if (ReferencesOwnTypeParameter(sig, openType)) return true;
                        break;
                    case MethodSpecification { Signature: { } gsig }:
                        foreach (var arg in gsig.TypeArguments)
                            if (ReferencesOwnTypeParameter(arg, openType))
                                return true;
                        break;
                    case MemberReference { DeclaringType: TypeSpecification { Signature: { } declSig } }:
                        if (ReferencesOwnTypeParameter(declSig, openType)) return true;
                        break;
                    case StandAloneSignature { Signature: MethodSignature calli }:
                        if (ReferencesOwnTypeParameter(calli.ReturnType, openType)) return true;
                        foreach (var parameter in calli.ParameterTypes)
                            if (ReferencesOwnTypeParameter(parameter, openType))
                                return true;
                        break;
                }
        }

        return false;
    }

    private static bool ReferencesOwnTypeParameter(TypeSignature sig, TypeDefinition owner)
    {
        return sig switch
        {
            GenericParameterSignature { ParameterType: GenericParameterType.Type } gps =>
                gps.Index < owner.GenericParameters.Count,
            GenericInstanceTypeSignature gi => gi.TypeArguments.Any(arg => ReferencesOwnTypeParameter(arg, owner)),
            TypeSpecificationSignature spec => ReferencesOwnTypeParameter(spec.BaseType, owner),
            FunctionPointerTypeSignature { Signature: { } fpsig } =>
                ReferencesOwnTypeParameter(fpsig.ReturnType, owner)
                || fpsig.ParameterTypes.Any(p => ReferencesOwnTypeParameter(p, owner)),
            _ => false
        };
    }

    /// <summary>Determines whether a constructor's body does nothing but call its base.</summary>
    public static bool IsTrivialConstructor(MethodDefinition ctor)
    {
        if (ctor.CilMethodBody is not { } body) return false;

        List<CilInstruction> instructions = [.. body.Instructions.Where(i => i.OpCode.Code != CilCode.Nop)];
        if (instructions.Count != 3
            || !instructions[0].IsLdarg()
            || instructions[0].GetParameterIndex() != 0
            || instructions[1].OpCode.Code != CilCode.Call
            || instructions[1].Operand is not IMethodDescriptor baseCtor
            || baseCtor.Name != ".ctor"
            || instructions[2].OpCode.Code != CilCode.Ret)
            return false;

        // A framework base with state is built by its constructor.
        return OwnDefinitions.FindMethod(baseCtor) is not { } declaredBase
            ? baseCtor.DeclaringType?.ToTypeDefOrRef() is not { } framework || !FrameworkBaseState.HoldsState(framework)
            : !ReferenceEquals(declaredBase, ctor) && IsTrivialConstructor(declaredBase);
    }

    public static bool BaseCallIsRunnable(MethodDefinition ctor)
    {
        if (ctor.CilMethodBody is not { } body) return false;

        foreach (var instruction in body.Instructions)
        {
            if (instruction.OpCode.Code != CilCode.Call) continue;
            if (instruction.Operand is not IMethodDescriptor callee || callee.Name != ".ctor") continue;

            if (callee.DeclaringType is TypeDefinition) return true;
            if (FrameworkBaseState.TryBaseConstructorCells(callee, out _)) return true;

            return FrameworkBaseState.IsStateless(callee);
        }

        // A value type's constructor calls no base.
        return true;
    }
}
