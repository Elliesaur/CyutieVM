using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Binds a <c>call</c> or <c>newobj</c> operand to the external method it names.</summary>
internal static class ExternalBinder
{
    private static readonly string WordTypeName = CorLibScalars.Of(ElementType.I8)!.FullName;

    public static ExternalCallInfo Resolve(IMethodDescriptor descriptor)
    {
        return Bind(descriptor, false, HostHolderOperands.None, HostObjectTypes.None);
    }

    /// <summary>Resolves a call that passes the host an object only a holder can represent.</summary>
    public static ExternalCallInfo Resolve(
        IMethodDescriptor descriptor, HostHolderOperands held, HostObjectTypes? holders = null)
    {
        return Bind(descriptor, false, held, holders ?? HostObjectTypes.None);
    }

    /// <summary>
    ///     Resolves <paramref name="descriptor" /> to a method of this module that was kept as a renamed CLR body.
    /// </summary>
    public static ExternalCallInfo ResolveSameModule(IMethodDescriptor descriptor, HostObjectTypes? holders = null)
    {
        return Bind(descriptor, true, HostHolderOperands.None, holders ?? HostObjectTypes.None);
    }

    private static ExternalCallInfo Bind(
        IMethodDescriptor descriptor, bool sameModule, HostHolderOperands holders, HostObjectTypes heldTypes)
    {
        var declaring = descriptor.DeclaringType;
        if (declaring is null)
            throw new NotSupportedException("A call with no declaring type is not supported.");
        if (!sameModule && declaring is TypeDefinition)
            throw new NotSupportedException(
                "A call into a user method is not a host call unless this compile kept the callee as a renamed body.");

        // The two sides write a constructed name differently. The host is given the open type and its arguments.
        var instance = ConstructedInstanceOf(declaring);
        var typeArgumentNames = instance is null ? [] : TypeArgumentNamesOf(declaring, instance, sameModule);
        var openDeclaringType = instance?.GenericType ?? declaring;

        if (!sameModule && openDeclaringType is TypeDefinition)
            throw new NotSupportedException(
                "A call into a user method is not a host call unless this compile kept the callee as a renamed body.");

        var signature = descriptor.Signature
                        ?? throw new NotSupportedException(
                            "A call to a member with no resolvable signature is not supported.");

        // Without a holder or a level below creating it on the host, the receiver is cells the CLR would misread. A
        // module struct never has one.
        if (sameModule && signature.HasThis && openDeclaringType is TypeDefinition receiver
            && (receiver.IsValueType
                || (!heldTypes.IsHostObject(receiver.ToTypeSignature(false)) && !IsMadeOnHost(receiver))))
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} is an instance method kept as CLR code on a type this module "
                + "declares. This compiler may have dissolved its receiver into cells the host cannot read.");

        // The checks below need the instantiation's arguments in place of the type's parameters.
        if (instance is { } constructed)
            signature = signature.InstantiateGenericTypes(GenericContext.FromType(constructed));

        // The checks below read method arguments too. Only an uninstantiated open method keeps its placeholders.
        var methodInstance = (descriptor as MethodSpecification)?.Signature;
        var methodArgumentNames = methodInstance is null
            ? []
            : MethodArgumentNamesOf(declaring, descriptor, methodInstance, heldTypes);

        if (methodInstance is { } instantiated)
        {
            signature = signature.InstantiateGenericTypes(new GenericContext(null, instantiated));
            signature.Attributes &= ~CallingConventionAttributes.Generic;
            signature.GenericParameterCount = 0;
        }

        if (declaring.IsTypeOf("System.Threading", "Monitor")
            && !(descriptor is IModuleProvider { ContextModule: { } owner } && MonitorLocks.Holds(owner)))
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} locks an object through the holder the host keeps for it but "
                + "no holder is found in a compile that a level is compiled over.");

        // The byref clause below would refuse these too. This gives the real reason.
        if (declaring.IsTypeOf("System.Threading", "Interlocked"))
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} is an atomic operation but this VM's eight opcodes carry no "
                + "atomic primitive.");

        var isConstructor = descriptor.Name == ".ctor";

        // The host cannot invoke an open definition. A site that names an instantiation was substituted above.
        if (signature.GenericParameterCount > 0)
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} is an open generic method with no instantiation the host "
                + "could invoke.");

        // LiftCore.RequireMarshallableReferences checks object parameters and receivers later. Async builders must be
        // read first because a by reference state machine trips the refusals below.
        var builder = AsyncBuilderMarshal.IsBuilder(declaring);

        List<string> parameterNames = [];
        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            var parameterType = signature.ParameterTypes[i];

            // The thunk builds the holder from the address.
            if (holders.ByPosition.ContainsKey(i))
            {
                parameterNames.Add(WordTypeName);

                continue;
            }

            // A release build's state machine stored by value lives in a frame that is gone when a continuation
            // resumes.
            if (builder && parameterType is ByReferenceTypeSignature held
                        && AsyncBuilderMarshal.IsStateMachineByValue(held.BaseType))
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} is passed the state machine '{held.BaseType.FullName}' "
                    + "that this program stores by value. A value in a frame does not outlive the frame or the run.");

            // The blob reads these cells and the host receives their values.
            if (builder && AsyncBuilderMarshal.OperandOf(parameterType) is var operand
                        && operand != AsyncBuilderOperand.Ordinary)
            {
                // A thunk writes the state machine's entry address as a constant.
                parameterNames.Add(operand == AsyncBuilderOperand.StateMachine
                    ? WordTypeName
                    : ((ByReferenceTypeSignature)parameterType).BaseType.FullName
                      ?? throw new NotSupportedException(
                          $"A parameter of {declaring.FullName}::{descriptor.Name} has no resolvable type "
                          + $"name."));

                continue;
            }

            if (parameterType is ByReferenceTypeSignature or PointerTypeSignature)
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} takes a byref or pointer parameter and the host cannot "
                    + "use a VM address for it.");
            // Only spans folded by the `params` inline array recognizer get past this.
            if (IsByRefLike(parameterType))
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} takes the ref struct '{parameterType.FullName}'. It "
                    + "holds a reference into memory the machine does not share and cannot be boxed as an argument.");
            if (parameterType is GenericParameterSignature)
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} takes a generic parameter and the host cannot bind "
                    + "that.");
            // A type this module declares may have been dissolved. The host call boundary would read it as an object
            // table handle.
            if (NamesDeclaredType(parameterType, descriptor) && !heldTypes.IsHostObject(parameterType))
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} takes '{parameterType.FullName}' that this module "
                    + "declares. This compiler may have dissolved its values into cells the host cannot read.");
            parameterNames.Add(parameterType.FullName
                               ?? throw new NotSupportedException(
                                   $"A parameter of {declaring.FullName}::{descriptor.Name} has no resolvable type "
                                   + $"name."));
        }

        if (!isConstructor && signature.ReturnType is ByReferenceTypeSignature or PointerTypeSignature)
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} returns a byref or pointer that cannot pass the host "
                + "boundary.");

        // A ref struct such as a span cannot be boxed.
        var made = isConstructor ? (declaring as ITypeDefOrRef)?.ToTypeSignature(true) : signature.ReturnType;
        if (made is not null && made.IsRefStruct())
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} makes the ref struct '{made.FullName}'. It holds a reference "
                + "into memory the machine does not share and cannot be boxed to return.");

        // A returned value of a module type is an object table handle that this compiler's code would read as a heap
        // address.
        if (!isConstructor && NamesDeclaredType(signature.ReturnType, descriptor)
                           && !heldTypes.IsHostObject(signature.ReturnType))
            throw new NotSupportedException(
                $"{declaring.FullName}::{descriptor.Name} returns '{signature.ReturnType?.FullName}' that this module "
                + "declares and it comes back as a handle.");

        // The emitted host method must know whether the receiver is stored by value. An unresolved reference demotes
        // only this call site.
        if ((isConstructor || signature.HasThis) && declaring is not TypeSpecification)
        {
            declaring.Resolve((declaring as IModuleProvider)?.ContextModule?.RuntimeContext,
                out var declaringDefinition);
            if (declaringDefinition is null)
                throw new NotSupportedException(
                    $"{declaring.FullName} does not resolve and a boundary host call cannot distinguish a value "
                    + "receiver from a reference one.");
        }

        var declaringName = openDeclaringType.FullName
                            ?? throw new NotSupportedException(
                                "A call whose declaring type has no name is not supported.");

        var reference = new ExternalMethodRef(
            (openDeclaringType.Scope as AssemblyReference)?.Name ?? openDeclaringType.Scope?.GetAssembly()?.Name,
            declaringName,
            descriptor.Name ?? throw new NotSupportedException("A call to an unnamed member is not supported."),
            string.Join(ExternalMethodRef.ParameterSeparator, parameterNames),
            isConstructor,
            !isConstructor && signature.HasThis,
            string.Join(ExternalMethodRef.ParameterSeparator, typeArgumentNames),
            string.Join(ExternalMethodRef.ParameterSeparator, methodArgumentNames),
            holders.Signature);

        return new ExternalCallInfo(reference, descriptor);
    }

    private static string[] MethodArgumentNamesOf(
        ITypeDescriptor declaring,
        IMethodDescriptor descriptor,
        GenericInstanceMethodSignature instance,
        HostObjectTypes heldTypes)
    {
        var builder = AsyncBuilderMarshal.IsBuilder(declaring);
        var names = new string[instance.TypeArguments.Count];
        for (var i = 0; i < names.Length; i++)
        {
            var argument = instance.TypeArguments[i];

            // Type arguments are read first. A by value state machine must be refused here too.
            if (builder && AsyncBuilderMarshal.IsStateMachineByValue(argument))
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} is instantiated with the state machine "
                    + $"'{argument.FullName}' that this program holds by value. A value in a frame outlives neither "
                    + "the frame nor the run.");

            if (builder && AsyncBuilderMarshal.IsStateMachine(argument))
            {
                names[i] = argument.FullName
                           ?? throw new NotSupportedException(
                               $"{declaring.FullName}::{descriptor.Name} is instantiated with a state "
                               + "machine that has no resolvable type name.");

                continue;
            }

            if (argument is GenericParameterSignature)
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} is instantiated with a generic parameter that names no "
                    + "type the host can bind.");
            if (NamesDeclaredType(argument, descriptor) && !heldTypes.IsHostObject(argument))
                throw new NotSupportedException(
                    $"{declaring.FullName}::{descriptor.Name} is instantiated with '{argument.FullName}' that this "
                    + "module declares. This compiler may have dissolved its values into cells the host cannot read.");

            names[i] = argument.FullName
                       ?? throw new NotSupportedException(
                           $"A type argument of {declaring.FullName}::{descriptor.Name} has no resolvable type name.");
        }

        return names;
    }

    private static bool IsMadeOnHost(TypeDefinition type)
    {
        return type.DeclaringModule is { } module && HostObjectsRewrite.InnerHostClasses(module).Contains(type);
    }

    // An enum is exempt because its value is its underlying number on both sides. A synthesized signature may name the
    // framework's own definition of a type.
    private static bool NamesDeclaredType(TypeSignature? type, IMethodDescriptor caller)
    {
        return type switch
        {
            TypeDefOrRefSignature named => named.Type is TypeDefinition { IsEnum: false } definition
                                           && (caller is not IModuleProvider { ContextModule: { } module }
                                               || ReferenceEquals(definition.DeclaringModule, module)),
            SzArrayTypeSignature array => NamesDeclaredType(array.BaseType, caller),
            ArrayTypeSignature array => NamesDeclaredType(array.BaseType, caller),
            _ => false
        };
    }

    internal static bool NamesDeclaredStruct(TypeSignature? type)
    {
        return type switch
        {
            TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: true, IsEnum: false } } => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(NamesDeclaredStruct),
            SzArrayTypeSignature array => NamesDeclaredStruct(array.BaseType),
            ArrayTypeSignature array => NamesDeclaredStruct(array.BaseType),
            _ => false
        };
    }

    private static GenericInstanceTypeSignature? ConstructedInstanceOf(ITypeDescriptor declaring)
    {
        if (declaring is not TypeSpecification specification) return null;

        return specification.Signature as GenericInstanceTypeSignature
               ?? throw new NotSupportedException(
                   $"A call declared by the type specification {declaring.FullName} is not supported unless it is a "
                   + "generic instantiation.");
    }

    private static bool IsByRefLike(TypeSignature parameterType)
    {
        // Spans are passed as a host array. LiftCore requires that array at the call site.
        return !parameterType.IsReadOnlySpan() && !parameterType.IsSpan() && parameterType.IsRefStruct();
    }

    private static string[] TypeArgumentNamesOf(
        ITypeDescriptor declaring, GenericInstanceTypeSignature instance, bool sameModule)
    {
        var names = new string[instance.TypeArguments.Count];
        for (var i = 0; i < names.Length; i++)
        {
            var argument = instance.TypeArguments[i];
            if (argument is GenericParameterSignature)
                throw new NotSupportedException(
                    $"A call into {declaring.FullName} names an open generic parameter as a type argument and the host "
                    + "cannot construct the type from it.");

            if (!sameModule && NamesDeclaredStruct(argument))
                throw new NotSupportedException(
                    $"A call into {declaring.FullName} names '{argument.FullName}' as a type argument. It holds a "
                    + "struct this module declares and the host has no type to build the framework type over.");

            names[i] = argument.FullName
                       ?? throw new NotSupportedException(
                           $"A type argument of {declaring.FullName} has no resolvable type name.");
        }

        return names;
    }
}
