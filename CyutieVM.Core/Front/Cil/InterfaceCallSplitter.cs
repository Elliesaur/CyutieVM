using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Splits calls on framework interface values into a path for program objects and one for host objects by a type
///     test.
/// </summary>
internal sealed class InterfaceCallSplitter
{
    private readonly ModuleDefinition _module;
    private readonly List<TypeDefinition> _classes;

    private InterfaceCallSplitter(ModuleDefinition module)
    {
        _module = module;
        _classes =
        [
            .. module.GetAllTypes().Where(type => type is
            {
                IsInterface: false, IsAbstract: false, IsValueType: false, GenericParameters.Count: 0
            })
        ];
    }

    public static void Run(ModuleDefinition module)
    {
        var rewrite = new InterfaceCallSplitter(module);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods).ToList())
            if (method.CilMethodBody is { } body)
                rewrite.Rewrite(body);
    }

    private void Rewrite(CilMethodBody body)
    {
        var heights = StackHeights.Of(body);
        if (heights.Conflicted) return;

        var stack = LiftedBody.Of(body).Stack;

        // The added branches leave the stack below the call's operands untouched.
        List<(CilInstruction Call, List<(TypeDefinition Class, MethodDefinition Member)> Owned)> receivers = [];
        List<(CilInstruction Call, int Operand, List<TypeDefinition> Classes)> arguments = [];
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            // A prefixed call such as a constrained one takes its receiver as an address.
            if (body.Instructions[at] is not { Operand: IMethodDescriptor { Signature: { } signature } callee } call
                || call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)
                || (at > 0 && body.Instructions[at - 1].OpCode.OpCodeType == CilOpCodeType.Prefix)
                || OwnDefinitions.FindMethod(callee) is not null)
                continue;

            var receiving = signature.HasThis && call.OpCode.Code != CilCode.Newobj;
            var operands = signature.ParameterTypes.Count + (receiving ? 1 : 0);
            if (heights.At(at) is not { } height || height < operands) continue;

            // Only a value typed as the interface is split. The lowering already knows a value typed as a program
            // class.
            if (call.OpCode.Code == CilCode.Callvirt && Owned(callee) is { } owned)
            {
                if (!IsOwnTyped(stack, body, call, operands - 1)) receivers.Add((call, owned));
            }
            else if (FindOperand(callee, receiving) is var (operand, classes)
                     && !IsOwnTyped(stack, body, call, operands - 1 - operand))
            {
                arguments.Add((call, operand, classes));
            }
        }

        foreach (var (call, owned) in receivers) Split(body, call, owned);
        foreach (var (call, operand, classes) in arguments) SplitArgument(body, call, operand, classes);

        if (receivers.Count + arguments.Count > 0) body.Instructions.CalculateOffsets();
    }

    private static bool IsOwnTyped(StackProducers stack, CilMethodBody body, CilInstruction call, int depth)
    {
        if (stack.Find(call, depth) is not { } producer) return false;
        if (producer.IsLdarg() && body.Owner is { IsStatic: false } owner
                               && producer.GetParameter(owner.Parameters).Index == -1)
            return true;

        return StackProducers.TypeOf(producer, body) is TypeDefOrRefSignature { Type: TypeDefinition };
    }

    private (int Operand, List<TypeDefinition> Classes)? FindOperand(IMethodDescriptor callee, bool receiving)
    {
        var context = GenericContext.FromMethod(callee);
        var parameters = callee.Signature!.ParameterTypes;
        for (var at = 0; at < parameters.Count; at++)
            if (parameters[at].InstantiateGenericTypes(context) is { IsValueType: false } declared
                && declared.ToTypeDefOrRef() is { } contract
                && Implementors(contract) is { } classes)
                return ((receiving ? 1 : 0) + at, classes);

        return null;
    }

    // Returns null if no program class implements the interface or if variance may let another instantiation match. The
    // type test would pass the objects of such a class to the host.
    private List<(TypeDefinition Class, MethodDefinition Member)>? Owned(IMethodDescriptor callee)
    {
        if (callee.DeclaringType is not ITypeDefOrRef contract || Implementors(contract) is not { } classes)
            return null;

        List<(TypeDefinition Class, MethodDefinition Member)> owned = [];
        foreach (var type in classes)
        {
            if (Implementation(type, callee) is not { } member) return null;
            owned.Add((type, member));
        }

        return owned;
    }

    // Also returns null when another instantiation could match through variance.
    private List<TypeDefinition>? Implementors(ITypeDefOrRef contract)
    {
        if (contract.ResolveDefinition() is not { IsInterface: true } definition
            || ReferenceEquals(definition.DeclaringModule, _module))
            return null;

        var wanted = contract.ToTypeSignature(false);
        var implementedAtAll = false;
        List<TypeDefinition> classes = [];
        foreach (var type in _classes)
        {
            var implemented = Contracts(type).Where(one => SameDefinition(one, definition)).ToList();
            if (implemented.Count == 0) continue;

            implementedAtAll = true;
            if (implemented.Any(one => SignatureComparer.Default.Equals(one.ToTypeSignature(false), wanted)))
                classes.Add(type);
            else if (wanted is GenericInstanceTypeSignature generic
                     && implemented.Any(one => one.ToTypeSignature(false) is GenericInstanceTypeSignature other
                                               && Variance.MayStandFor(other, generic)))
                return null;
        }

        return implementedAtAll ? classes : null;
    }

    private static IEnumerable<ITypeDefOrRef> Contracts(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
            foreach (var implemented in level.Interfaces)
                if (implemented.Interface is { } contract)
                    yield return contract;
    }

    private static bool SameDefinition(ITypeDefOrRef contract, TypeDefinition definition)
    {
        return contract.ResolveDefinition() is { } resolved && ReferenceEquals(resolved, definition);
    }

    // An explicit implementation is listed in a class's implementation map. Otherwise a virtual method with the same
    // name and instantiated parameters is used. Base classes are searched too.
    private static MethodDefinition? Implementation(TypeDefinition type, IMethodDescriptor callee)
    {
        var context = GenericContext.FromMethod(callee);
        TypeSignature[] parameters =
            [.. callee.Signature!.ParameterTypes.Select(parameter => parameter.InstantiateGenericTypes(context))];

        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
        {
            foreach (var mapped in level.MethodImplementations)
                if (mapped.Declaration is { } declaration && SignatureComparer.Default.Equals(declaration, callee)
                                                          && mapped.Body is MethodDefinition body)
                    return body;

            if (level.Methods.FirstOrDefault(candidate =>
                    candidate is { IsVirtual: true, IsStatic: false, IsPublic: true }
                    && candidate.Name == callee.Name
                    && candidate.Signature is { } signature
                    && signature.ParameterTypes.SequenceEqual(parameters, SignatureComparer.Default)) is { } own)
                return own;
        }

        return null;
    }

    private void Split(
        CilMethodBody body, CilInstruction call, List<(TypeDefinition Class, MethodDefinition Member)> owned)
    {
        var code = body.Instructions;
        var corlib = _module.CorLibTypeFactory;
        var callee = (IMethodDescriptor)call.Operand!;
        var context = GenericContext.FromMethod(callee);

        var receiver = body.Declare(new CilLocalVariable(corlib.Object));
        CilLocalVariable[] arguments =
        [
            .. callee.Signature!.ParameterTypes.Select(parameter =>
                body.Declare(new CilLocalVariable(parameter.InstantiateGenericTypes(context))))
        ];
        var returned = callee.Signature.ReturnType.InstantiateGenericTypes(context);
        var result = returned.ElementType == ElementType.Void
            ? null
            : body.Declare(new CilLocalVariable(returned));

        List<CilInstruction> split = [];
        foreach (var argument in arguments.Reverse()) split.Add(new CilInstruction(CilOpCodes.Stloc, argument));
        split.Add(new CilInstruction(CilOpCodes.Stloc, receiver));

        var done = result is null ? new CilInstruction(CilOpCodes.Nop) : new CilInstruction(CilOpCodes.Ldloc, result);
        var host = new CilInstruction(CilOpCodes.Ldloc, receiver);
        var tests = owned.Select(_ => new CilInstruction(CilOpCodes.Ldloc, receiver)).ToList();
        tests.Add(host);

        for (var at = 0; at < owned.Count; at++)
        {
            var (type, member) = owned[at];
            var typed = body.Declare(new CilLocalVariable(type.ToTypeSignature(false)));
            split.Add(tests[at]);
            split.Add(new CilInstruction(CilOpCodes.Isinst, type));
            split.Add(new CilInstruction(CilOpCodes.Stloc, typed));
            split.Add(new CilInstruction(CilOpCodes.Ldloc, typed));
            split.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(tests[at + 1])));
            split.Add(new CilInstruction(CilOpCodes.Ldloc, typed));
            split.AddRange(arguments.Select(argument => new CilInstruction(CilOpCodes.Ldloc, argument)));
            // A member that nothing can override is called directly.
            split.Add(new CilInstruction(
                member.IsFinal || !member.IsVirtual || type.IsSealed ? CilOpCodes.Call : CilOpCodes.Callvirt, member));
            if (result is not null) split.Add(new CilInstruction(CilOpCodes.Stloc, result));
            split.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)));
        }

        // A receiver of an interface that arrays implement may be an array the engine made and is not marked as the
        // host's. The boundary copies it or the lowering refuses it.
        split.Add(host);
        if (callee.DeclaringType is not ITypeDefOrRef declaring
            || !ArrayMarshalSynthesis.IsPassedArray(declaring.ToTypeSignature(false)))
            split.Add(new CilInstruction(CilOpCodes.Call, HostObjectMark.HeldBy(_module)));

        split.AddRange(arguments.Select(argument => new CilInstruction(CilOpCodes.Ldloc, argument)));
        split.Add(new CilInstruction(CilOpCodes.Callvirt, callee));
        if (result is not null) split.Add(new CilInstruction(CilOpCodes.Stloc, result));
        split.Add(done);

        // The call instruction is reused as the first store to keep branches to it valid.
        call.Become(split[0].OpCode, split[0].Operand);
        code.InsertRange(code.IndexOf(call) + 1, split.Skip(1));
    }

    // A program object is passed through a local of its class to give the lowering its type. Other values are passed as
    // host objects.
    private void SplitArgument(CilMethodBody body, CilInstruction call, int operand, List<TypeDefinition> classes)
    {
        var code = body.Instructions;
        var corlib = _module.CorLibTypeFactory;
        var callee = (IMethodDescriptor)call.Operand!;
        var context = GenericContext.FromMethod(callee);
        var receiving = callee.Signature!.HasThis && call.OpCode.Code != CilCode.Newobj;

        List<TypeSignature> types = receiving ? [corlib.Object] : [];
        types.AddRange(callee.Signature.ParameterTypes.Select(parameter => parameter.InstantiateGenericTypes(context)));
        CilLocalVariable[] operands = [.. types.Select(type => body.Declare(new CilLocalVariable(type)))];

        var returned = call.OpCode.Code == CilCode.Newobj
            ? ((ITypeDefOrRef)callee.DeclaringType!).ToTypeSignature(false)
            : callee.Signature.ReturnType.InstantiateGenericTypes(context);
        var result = returned.ElementType == ElementType.Void
            ? null
            : body.Declare(new CilLocalVariable(returned));

        List<CilInstruction> Reload(CilLocalVariable passed, MethodDefinition? mark)
        {
            List<CilInstruction> run = [];
            for (var at = 0; at < operands.Length; at++)
            {
                run.Add(new CilInstruction(CilOpCodes.Ldloc, at == operand ? passed : operands[at]));
                if (at == operand && mark is not null) run.Add(new CilInstruction(CilOpCodes.Call, mark));
            }

            run.Add(new CilInstruction(call.OpCode, callee));
            if (result is not null) run.Add(new CilInstruction(CilOpCodes.Stloc, result));

            return run;
        }

        // A value that could be an array the engine made is not marked as the host's. The boundary tells such arrays
        // apart at run time.
        var done = result is null ? new CilInstruction(CilOpCodes.Nop) : new CilInstruction(CilOpCodes.Ldloc, result);
        var hosted = ArrayMarshalSynthesis.IsPassedArray(types[operand])
            ? Reload(operands[operand], null)
            : Reload(operands[operand], HostObjectMark.HeldBy(_module));
        var tests = classes.Select(_ => new CilInstruction(CilOpCodes.Ldloc, operands[operand])).ToList();
        tests.Add(hosted[0]);

        List<CilInstruction> split =
            [.. operands.Reverse().Select(local => new CilInstruction(CilOpCodes.Stloc, local))];
        for (var at = 0; at < classes.Count; at++)
        {
            var typed = body.Declare(new CilLocalVariable(classes[at].ToTypeSignature(false)));
            split.Add(tests[at]);
            split.Add(new CilInstruction(CilOpCodes.Isinst, classes[at]));
            split.Add(new CilInstruction(CilOpCodes.Stloc, typed));
            split.Add(new CilInstruction(CilOpCodes.Ldloc, typed));
            split.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(tests[at + 1])));
            split.AddRange(Reload(typed, HostObjectMark.OwnedBy(_module)));
            split.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(done)));
        }

        split.AddRange(hosted);
        split.Add(done);

        // The call instruction is reused as the first store to keep branches to it valid.
        call.Become(split[0].OpCode, split[0].Operand);
        code.InsertRange(code.IndexOf(call) + 1, split.Skip(1));
    }
}
