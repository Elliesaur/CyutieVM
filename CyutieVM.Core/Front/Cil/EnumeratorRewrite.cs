using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Stores a framework collection's enumerator behind its interface to keep a foreach from taking an address.
/// </summary>
internal sealed class EnumeratorRewrite : IInputRewrite
{
    private const string MoveNext = "MoveNext";
    private const string Current = "get_Current";
    private const string Dispose = "Dispose";

    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        var bodies = module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .ToArray();

        var fields = module.GetAllTypes()
            .Where(type => type.GenericParameters.Count == 0)
            .SelectMany(type => type.Fields)
            .Where(field => field.Signature is { } signature && IsFrameworkEnumerator(module, signature.FieldType))
            .ToArray();

        foreach (var field in fields)
            RewriteField(module, bodies, field);

        foreach (var body in bodies)
            RewriteLocals(module, body);
    }

    private static void RewriteField(ModuleDefinition module, CilMethodBody[] bodies, FieldDefinition field)
    {
        var users = bodies
            .Where(body => body.Instructions.Any(instruction => ReferenceEquals(instruction.Operand, field)))
            .ToArray();
        var type = field.Signature!.FieldType;

        foreach (var body in users)
            body.Instructions.ExpandMacros();

        TypeSignature? element = null;
        var plain = users.All(body => Read(module, body.Instructions, field, type, ref element));
        if (plain && element is not null && !IsModuleStruct(module, element))
        {
            foreach (var body in users)
                Rewrite(module, body.Instructions, field, element);

            field.Signature = new FieldSignature(EnumeratorOf(module, element));
        }

        foreach (var body in users)
            body.Instructions.OptimizeMacros();
    }

    private static void RewriteLocals(ModuleDefinition module, CilMethodBody body)
    {
        var locals = body.LocalVariables.Where(local => IsFrameworkEnumerator(module, local.VariableType)).ToArray();
        if (locals.Length == 0) return;

        var instructions = body.Instructions;
        instructions.ExpandMacros();
        foreach (var local in locals)
        {
            TypeSignature? element = null;
            var type = local.VariableType;
            if (!Read(module, instructions, local, type, ref element)
                || element is null
                || IsModuleStruct(module, element))
                continue;

            Rewrite(module, instructions, local, element);
            local.VariableType = EnumeratorOf(module, element);
        }

        instructions.OptimizeMacros();
    }

    private static bool Read(
        ModuleDefinition module, CilInstructionCollection instructions, object slot, TypeSignature type,
        ref TypeSignature? element)
    {
        for (var at = 0; at < instructions.Count; at++)
        {
            if (!ReferenceEquals(instructions[at].Operand, slot)) continue;

            switch (instructions[at].OpCode.Code)
            {
                case CilCode.Stloc or CilCode.Stfld:
                    if (at == 0 || !IsGetEnumerator(module, instructions[at - 1], type)) return false;

                    continue;
                case CilCode.Ldloca or CilCode.Ldflda when at + 1 < instructions.Count:
                    var next = instructions[at + 1];
                    if (next.OpCode.Code == CilCode.Initobj && Names(module, next.Operand, type))
                        continue;

                    if (CallOf(module, instructions, at + 1, type) is not { } call)
                        return false;

                    if (call.Name == Current && next.OpCode.Code == CilCode.Call)
                        element ??= call.Signature!.ReturnType.InstantiateGenericTypes(
                            AsmResolver.DotNet.Signatures.GenericContext.FromType(type));
                    continue;
                default:
                    return false;
            }
        }

        return true;
    }

    private static IMethodDescriptor? CallOf(
        ModuleDefinition module, CilInstructionCollection instructions, int at, TypeSignature type)
    {
        var instruction = instructions[at];
        if (instruction.OpCode.Code == CilCode.Constrained)
        {
            if (!Names(module, instruction.Operand, type)
                || at + 1 >= instructions.Count
                || instructions[at + 1].OpCode.Code != CilCode.Callvirt)
                return null;

            instruction = instructions[at + 1];
        }
        else if (instruction.OpCode.Code != CilCode.Call
                 || instruction.Operand is not IMethodDescriptor { DeclaringType: { } owner }
                 || !Names(module, owner, type))
        {
            return null;
        }

        return instruction.Operand is IMethodDescriptor { Name: { } name } method
               && (name == MoveNext || name == Current || name == Dispose)
            ? method
            : null;
    }

    private static void Rewrite(
        ModuleDefinition module, CilInstructionCollection instructions, object slot, TypeSignature element)
    {
        var local = slot is CilLocalVariable;

        for (var at = 0; at < instructions.Count; at++)
        {
            var instruction = instructions[at];
            if (!ReferenceEquals(instruction.Operand, slot)) continue;

            if (instruction.OpCode.Code is CilCode.Stloc or CilCode.Stfld)
            {
                instructions[at - 1].Become(CilOpCodes.Callvirt, Enumerable(module, element));
                continue;
            }

            var next = instructions[at + 1];
            if (next.OpCode.Code == CilCode.Initobj)
            {
                instruction.Become(CilOpCodes.Ldnull, null);
                next.Become(local ? CilOpCodes.Stloc : CilOpCodes.Stfld, slot);
                at++;
                continue;
            }

            instruction.Become(local ? CilOpCodes.Ldloc : CilOpCodes.Ldfld, slot);
            if (next.OpCode.Code == CilCode.Constrained)
            {
                next.Become(CilOpCodes.Nop, null);
                continue;
            }

            next.Become(CilOpCodes.Callvirt, Target(module, element, ((IMethodDescriptor)next.Operand!).Name!));
        }
    }

    private static MemberReference Target(ModuleDefinition module, TypeSignature element, string name)
    {
        var factory = module.CorLibTypeFactory;
        var scope = factory.CorLibScope;

        return name switch
        {
            MoveNext => scope.CreateTypeReference("System.Collections", "IEnumerator")
                .CreateMemberReference(MoveNext, MethodSignature.CreateInstance(factory.Boolean)),
            Current => EnumeratorOf(module, element).ToTypeDefOrRef()
                .CreateMemberReference(
                    Current,
                    MethodSignature.CreateInstance(new GenericParameterSignature(GenericParameterType.Type, 0))),
            _ => scope.CreateTypeReference("System", "IDisposable")
                .CreateMemberReference(Dispose, MethodSignature.CreateInstance(factory.Void))
        };
    }

    private static MemberReference Enumerable(ModuleDefinition module, TypeSignature element)
    {
        var yielding = EnumeratorOf(module, new GenericParameterSignature(GenericParameterType.Type, 0));

        return module.CorLibTypeFactory.CorLibScope
            .CreateTypeReference("System.Collections.Generic", "IEnumerable`1")
            .MakeGenericInstanceType(false, [element])
            .ToTypeDefOrRef()
            .CreateMemberReference("GetEnumerator", MethodSignature.CreateInstance(yielding));
    }

    private static bool IsGetEnumerator(ModuleDefinition module, CilInstruction instruction, TypeSignature type)
    {
        return instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt
               && instruction.Operand is IMethodDescriptor
               {
                   Name.Value: "GetEnumerator", DeclaringType: { } owner, Signature: { HasThis: true } signature
               } method
               && !owner.ToTypeSignature(module.RuntimeContext).IsValueType
               && SignatureComparer.Default.Equals(
                   signature.ReturnType.InstantiateGenericTypes(
                       AsmResolver.DotNet.Signatures.GenericContext.FromMethod(method)),
                   type);
    }

    private static GenericInstanceTypeSignature EnumeratorOf(ModuleDefinition module, TypeSignature element)
    {
        return module.CorLibTypeFactory.CorLibScope
            .CreateTypeReference("System.Collections.Generic", "IEnumerator`1")
            .MakeGenericInstanceType(false, [element]);
    }

    private static bool Names(ModuleDefinition module, object? operand, TypeSignature type)
    {
        return operand is ITypeDescriptor named
               && SignatureComparer.Default.Equals(named.ToTypeSignature(module.RuntimeContext), type);
    }

    private static bool IsFrameworkEnumerator(ModuleDefinition module, TypeSignature type)
    {
        return type.IsValueType
               && type.TryResolve(module.RuntimeContext, out var definition)
               && definition.DeclaringModule != module
               && definition.Interfaces.Any(implemented =>
                   implemented.Interface is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
                   && generic.GenericType.IsTypeOf("System.Collections.Generic", "IEnumerator`1"));
    }

    // An enum of the program is passed to the host as its number. Only a struct element cannot be passed.
    private static bool IsModuleStruct(ModuleDefinition module, TypeSignature type)
    {
        return type.IsValueType
               && type.TryResolve(module.RuntimeContext, out var definition)
               && definition.DeclaringModule == module
               && !definition.IsEnum;
    }
}
