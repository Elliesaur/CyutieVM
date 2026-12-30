using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the thunk through which a written module calls a framework method.</summary>
internal static class ExternalThunkEmitter
{
    public static MethodDefinition Emit(
        ModuleDefinition target,
        TypeDefinition holder,
        InjectedRuntime runtime,
        IMethodDescriptor callee,
        string name,
        IMethodDescriptor typeFromHandle,
        bool boundary = false,
        HostHolderOperands? held = null,
        DissolvedEntryPlan? entries = null)
    {
        if (callee.Signature is not { } signature)
            throw new NotSupportedException(
                $"{callee.FullName} has no signature and no thunk can be written for it.");

        var importer = target.DefaultImporter;
        var isConstructor = callee.Name == ".ctor";
        var isInstance = !isConstructor && signature.HasThis;
        var thunk = new MethodDefinition(
            name,
            MethodAttributes.Assembly | MethodAttributes.Static,
            MethodSignature.CreateStatic(
                target.CorLibTypeFactory.Int64,
                [
                    runtime.Port!.ToTypeSignature(),
                    target.CorLibTypeFactory.Int64.MakeSzArrayType()
                ]));
        holder.Methods.Add(thunk);

        var body = new CilMethodBody();
        thunk.CilMethodBody = body;
        var il = body.Instructions;

        // A value type receiver is a pointer to its boxed value. Generic parameters such as !0 must be substituted
        // because a thunk is not generic.
        var generics = new AsmResolver.DotNet.Signatures.GenericContext(
            (callee.DeclaringType as TypeSpecification)?.Signature as GenericInstanceTypeSignature,
            (callee as MethodSpecification)?.Signature);

        var receiverType = isInstance ? DeclaringTypeOf(callee) : null;
        var valueReceiver = receiverType is { IsValueType: true };

        var slot = 0;
        if (isInstance)
        {
            EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, receiverType!.Signature);
            if (valueReceiver) EmitReceiverAddress(il, body, importer, receiverType.Signature);
            else EmitUnboxOrDefault(il, body, importer, receiverType.Signature);
        }

        // An async builder's operands arrive as cell contents. The thunk passes the address of its own local copy.
        var builder = AsyncBuilderMarshal.IsBuilder(callee.DeclaringType);

        var holders = held ?? HostHolderOperands.None;
        var position = -1;

        foreach (var declared in signature.ParameterTypes)
        {
            var parameter = declared.InstantiateGenericTypes(generics);
            position++;

            // A dissolved object arrives as an address alone. The host receives a holder that contains the address and
            // the member entry points.
            if (holders.ByPosition.TryGetValue(position, out var heldTypeId))
            {
                slot = EmitHostOperand(
                    il, body, runtime, importer, typeFromHandle, target, slot, parameter, heldTypeId,
                    entries);

                continue;
            }

            if (builder && AsyncBuilderMarshal.OperandOf(parameter) is var hostCall
                        && hostCall != AsyncBuilderOperand.Ordinary)
            {
                var machine = MachineOf(callee, entries);
                slot = EmitBuilderOperand(
                    il, body, runtime, importer, typeFromHandle, target, slot, hostCall, parameter,
                    entries?.EntriesFor(machine) is { } laid
                        ? laid[(int)StateMachineEntryRole.Resume]
                        : -1,
                    entries?.LevelOf(machine) ?? 0);

                continue;
            }

            // A span cannot be boxed and the host's array is passed in its place. It is converted to a span here.
            if (parameter is GenericInstanceTypeSignature { TypeArguments.Count: 1 } span
                && (span.GenericType.IsTypeOf("System", "ReadOnlySpan`1")
                    || span.GenericType.IsTypeOf("System", "Span`1")))
            {
                var array = span.TypeArguments[0].MakeSzArrayType();
                EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, array);
                il.Add(CilOpCodes.Unbox_Any, importer.ImportType(array.ToTypeDefOrRef()));
                il.Add(CilOpCodes.Call, importer.ImportMethod(SpanFromArray(span)));
                continue;
            }

            EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, parameter);
            EmitUnboxOrDefault(il, body, importer, parameter);
        }

        var returned = (isConstructor ? DeclaringTypeOf(callee).Signature : signature.ReturnType)
            .InstantiateGenericTypes(generics);
        var invoke = isConstructor
            ? CilOpCodes.Newobj
            : isInstance && !valueReceiver
                ? CilOpCodes.Callvirt
                : CilOpCodes.Call;

        // A written body takes the boundary as an extra last parameter. Untyped code cannot create it and it is read
        // from no slot.
        if (boundary) il.Add(CilOpCodes.Ldarg_0);

        il.Add(invoke, importer.ImportMethod(
            builder ? IsHostObject(callee, runtime) : callee));

        // The boundary takes every result as an object. A void result is passed as null.
        if (returned.ElementType == ElementType.Void)
            il.Add(CilOpCodes.Ldnull);
        else if (returned.IsValueType)
            il.Add(CilOpCodes.Box, importer.ImportType(returned.ToTypeDefOrRef()));

        il.Add(CilOpCodes.Ldtoken, importer.ImportType(returned.ToTypeDefOrRef()));
        il.Add(CilOpCodes.Call, typeFromHandle);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, importer.ImportMethod(runtime.Out!));
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        return thunk;
    }

    private static int EmitBuilderOperand(
        CilInstructionCollection il,
        CilMethodBody body,
        InjectedRuntime runtime,
        ReferenceImporter importer,
        IMethodDescriptor typeFromHandle,
        ModuleDefinition target,
        int slot,
        AsyncBuilderOperand hostCall,
        TypeSignature parameter,
        int resumption,
        int level)
    {
        if (hostCall == AsyncBuilderOperand.StateMachine)
        {
            if (runtime.StateMachineHolder is not { } holder || runtime.StateMachineHolderCtor is not { } hold)
                throw new NotSupportedException(
                    "A host call passes a state machine but this build injected no holder for one.");
            if (resumption < 0)
                throw new NotSupportedException(
                    $"A host call passes '{((ByReferenceTypeSignature)parameter).BaseType.FullName}' but this build "
                    + "wrote no entry to resume that one at.");

            var word = target.CorLibTypeFactory.Int64;
            var held = new CilLocalVariable(holder.ToTypeSignature());
            body.LocalVariables.Add(held);

            EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, word);
            EmitUnboxOrDefault(il, body, importer, word);
            il.Add(CilOpCodes.Ldc_I4, resumption);
            il.Add(CilOpCodes.Conv_I8);
            il.Add(CilOpCodes.Ldc_I4, level);
            il.Add(CilOpCodes.Newobj, hold);
            il.Add(CilOpCodes.Stloc, held);
            il.Add(CilOpCodes.Ldloca, held);

            return slot;
        }

        // A framework value kept by the host takes one slot that contains its handle.
        var value = ((ByReferenceTypeSignature)parameter).BaseType;
        var copy = new CilLocalVariable(value);
        body.LocalVariables.Add(copy);

        EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, value);
        EmitUnboxOrDefault(il, body, importer, value);
        il.Add(CilOpCodes.Stloc, copy);
        il.Add(CilOpCodes.Ldloca, copy);

        return slot;
    }

    private static int EmitHostOperand(
        CilInstructionCollection il,
        CilMethodBody body,
        InjectedRuntime runtime,
        ReferenceImporter importer,
        IMethodDescriptor typeFromHandle,
        ModuleDefinition target,
        int slot,
        TypeSignature parameter,
        int typeId,
        DissolvedEntryPlan? entries)
    {
        if (runtime.ValueTaskSourceHolder is not { } holder || runtime.ValueTaskSourceHolderCtor is not { } hold)
            throw new NotSupportedException(
                "A host call passes an object the host keeps but this build injected no holder for one.");

        if (entries?.EntriesForTypeId(typeId) is not { } laid)
            throw new NotSupportedException(
                $"A host call passes an instance of type {typeId} but this build wrote no entries for that type's "
                + "members.");

        var word = target.CorLibTypeFactory.Int64;

        var resultType = parameter is GenericInstanceTypeSignature { TypeArguments.Count: 1 } instance
            ? instance.TypeArguments[0]
            : target.CorLibTypeFactory.Object;

        var instantiated = new GenericInstanceTypeSignature(
            importer.ImportType(holder), false, [resultType]);
        var held = new CilLocalVariable(instantiated);
        body.LocalVariables.Add(held);

        EmitReadSlot(il, runtime, importer, typeFromHandle, slot++, word);
        EmitUnboxOrDefault(il, body, importer, word);

        il.Add(CilOpCodes.Ldc_I4, laid.Length);
        il.Add(CilOpCodes.Newarr, target.CorLibTypeFactory.Int32.Type);
        for (var role = 0; role < laid.Length; role++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, role);
            il.Add(CilOpCodes.Ldc_I4, laid[role]);
            il.Add(CilOpCodes.Stelem_I4);
        }

        il.Add(CilOpCodes.Ldc_I4, entries.GetTypeLevel(typeId));

        il.Add(CilOpCodes.Newobj, new MemberReference(
            instantiated.ToTypeDefOrRef(),
            ".ctor",
            MethodSignature.CreateInstance(
                target.CorLibTypeFactory.Void,
                [
                    target.CorLibTypeFactory.Int64,
                    target.CorLibTypeFactory.Int32.MakeSzArrayType(),
                    target.CorLibTypeFactory.Int32
                ])));
        il.Add(CilOpCodes.Stloc, held);
        il.Add(CilOpCodes.Ldloc, held);

        return slot;
    }

    private static TypeDefinition? MachineOf(IMethodDescriptor callee, DissolvedEntryPlan? entries)
    {
        if (entries is null) return null;
        if (callee is not MethodSpecification { Signature: { } instance }) return null;

        foreach (var argument in instance.TypeArguments)
            if (argument is TypeDefOrRefSignature { Type: TypeDefinition declared }
                && entries.EntriesFor(declared) is not null)
                return declared;

        return null;
    }

    private static IMethodDescriptor IsHostObject(IMethodDescriptor callee, InjectedRuntime runtime)
    {
        if (callee is not MethodSpecification { Signature: { } instance, Method: { } method }) return callee;
        if (runtime.StateMachineHolder is not { } holder) return callee;

        var arguments = new TypeSignature[instance.TypeArguments.Count];
        var substituted = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            if (AsyncBuilderMarshal.IsStateMachine(instance.TypeArguments[i]))
            {
                arguments[i] = holder.ToTypeSignature();
                substituted = true;

                continue;
            }

            arguments[i] = instance.TypeArguments[i];
        }

        return substituted
            ? new MethodSpecification(method, new GenericInstanceMethodSignature(arguments))
            : callee;
    }

    private static void EmitReceiverAddress(
        CilInstructionCollection il,
        CilMethodBody body,
        ReferenceImporter importer,
        TypeSignature declared)
    {
        var type = importer.ImportType(declared.ToTypeDefOrRef());
        var blank = new CilLocalVariable(declared);
        body.LocalVariables.Add(blank);

        var held = new CilInstructionLabel();
        var done = new CilInstructionLabel();

        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Brtrue, held);
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ldloca, blank);
        il.Add(CilOpCodes.Initobj, type);
        il.Add(CilOpCodes.Ldloca, blank);
        il.Add(CilOpCodes.Br, done);
        held.Instruction = il.Add(CilOpCodes.Unbox, type);
        done.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static void EmitUnboxOrDefault(
        CilInstructionCollection il,
        CilMethodBody body,
        ReferenceImporter importer,
        TypeSignature declared)
    {
        var type = importer.ImportType(declared.ToTypeDefOrRef());
        if (!declared.IsValueType)
        {
            il.Add(CilOpCodes.Unbox_Any, type);

            return;
        }

        var blank = new CilLocalVariable(declared);
        body.LocalVariables.Add(blank);

        var held = new CilInstructionLabel();
        var done = new CilInstructionLabel();

        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Brtrue, held);
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ldloca, blank);
        il.Add(CilOpCodes.Initobj, type);
        il.Add(CilOpCodes.Ldloc, blank);
        il.Add(CilOpCodes.Br, done);
        held.Instruction = il.Add(CilOpCodes.Unbox_Any, type);
        done.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static MemberReference SpanFromArray(GenericInstanceTypeSignature span)
    {
        var parameter = new GenericParameterSignature(GenericParameterType.Type, 0);

        return new MemberReference(
            span.ToTypeDefOrRef(),
            "op_Implicit",
            MethodSignature.CreateStatic(
                new GenericInstanceTypeSignature(span.GenericType, true, [parameter]),
                [parameter.MakeSzArrayType()]));
    }

    private static void EmitReadSlot(
        CilInstructionCollection il,
        InjectedRuntime runtime,
        ReferenceImporter importer,
        IMethodDescriptor typeFromHandle,
        int slot,
        TypeSignature declared)
    {
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldc_I4, slot);
        il.Add(CilOpCodes.Ldelem_I8);
        il.Add(CilOpCodes.Ldtoken, importer.ImportType(declared.ToTypeDefOrRef()));
        il.Add(CilOpCodes.Call, typeFromHandle);
        il.Add(CilOpCodes.Call, importer.ImportMethod(runtime.In!));
    }

    private static DeclaringType DeclaringTypeOf(IMethodDescriptor callee)
    {
        if (callee.DeclaringType is not ITypeDefOrRef declaring)
            throw new NotSupportedException(
                $"{callee.Name} has no declaring type and no thunk can be written for it.");

        if (declaring is TypeSpecification { Signature: { } constructed })
            return new DeclaringType(declaring, constructed, constructed.IsValueType);

        if (declaring.ResolveDefinition() is not { } definition)
            throw new NotSupportedException(
                $"{declaring.FullName} does not resolve and a thunk cannot distinguish a value receiver from a "
                + "reference one.");

        return new DeclaringType(declaring, declaring.ToTypeSignature(definition.IsValueType),
            definition.IsValueType);
    }

    private sealed record DeclaringType(ITypeDefOrRef Reference, TypeSignature Signature, bool IsValueType);
}
