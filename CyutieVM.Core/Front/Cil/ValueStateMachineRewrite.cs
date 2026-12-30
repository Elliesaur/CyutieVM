using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites a state machine a program stores by value into one it stores by reference.</summary>
internal static class ValueStateMachineRewrite
{
    private const string StateMachineInterface = "IAsyncStateMachine";

    public static IReadOnlyList<TypeDefinition> Apply(ModuleDefinition module)
    {
        List<TypeDefinition> rewritten = [];
        foreach (var machine in HostByValue(module))
        {
            if (!RecognizesAllMentions(module, machine)) continue;

            Reference(module, machine);
            foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
                RewriteBody(machine, method);

            rewritten.Add(machine);
        }

        return rewritten;
    }

    private static IReadOnlyList<TypeDefinition> HostByValue(ModuleDefinition module)
    {
        List<TypeDefinition> machines = [];
        foreach (var type in module.GetAllTypes())
        {
            if (!type.IsValueType) continue;

            foreach (var implemented in type.Interfaces)
                if (implemented.Interface?.Name?.ToString() == StateMachineInterface)
                {
                    machines.Add(type);

                    break;
                }
        }

        return machines;
    }

    private static bool RecognizesAllMentions(ModuleDefinition module, TypeDefinition machine)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            body.Instructions.ExpandMacros();
            foreach (var instruction in body.Instructions)
            {
                if (!MentionsByValue(instruction, machine)) continue;
                if (instruction.IsLdarg() || instruction.OpCode.Code is CilCode.Ldloca) continue;

                return false;
            }
        }

        return true;
    }

    private static bool MentionsByValue(CilInstruction instruction, TypeDefinition machine)
    {
        var named = instruction.Operand switch
        {
            CilLocalVariable local => local.VariableType,
            AsmResolver.DotNet.Collections.Parameter parameter =>
                (parameter.ParameterType as ByReferenceTypeSignature)?.BaseType ?? parameter.ParameterType,
            _ => null
        };

        return named is TypeDefOrRefSignature { Type: { } declared } && ReferenceEquals(declared, machine);
    }

    private static void Reference(ModuleDefinition module, TypeDefinition machine)
    {
        machine.BaseType = module.CorLibTypeFactory.Object.Type;

        var constructor = MethodDefinition.CreateConstructor(module, []);
        constructor.Attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
                                 | MethodAttributes.RuntimeSpecialName;
        machine.Methods.Add(constructor);

        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Call,
            module.DefaultImporter.ImportMethod(
                typeof(object).GetConstructor(Type.EmptyTypes)!));
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();
        constructor.CilMethodBody = body;

        // Field accesses work the same on a reference as on a pointer and need no change.
    }

    private static void RewriteBody(TypeDefinition machine, MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return;

        var instructions = body.Instructions;
        instructions.ExpandMacros();

        // Collected before anything is added because the holder added below has the same type.
        List<CilLocalVariable> declaredHere =
        [
            .. body.LocalVariables.Where(
                local => local.VariableType is TypeDefOrRefSignature { Type: { } named }
                         && ReferenceEquals(named, machine))
        ];

        CilLocalVariable? passed = null;
        object? source = null;

        for (var i = 0; i < instructions.Count; i++)
        {
            var instruction = instructions[i];
            if (!MentionsByValue(instruction, machine)) continue;

            // A by-reference builder argument is always last and its load is just before the call. The callee's last
            // parameter is checked because a field's receiver can also sit there.
            if (i + 1 < instructions.Count && PassesByReference(instructions[i + 1], machine))
            {
                passed ??= DeclareLocal(body, machine.ToTypeSignature());
                source ??= instruction.Operand;
                instruction.OpCode = CilOpCodes.Ldloca;
                instruction.Operand = passed;

                continue;
            }

            // Every other use is a field receiver and the reference serves as one.
            if (instruction.OpCode.Code == CilCode.Ldloca) instruction.OpCode = CilOpCodes.Ldloc;
        }

        // The holder is filled at the top because a store between two argument pushes would split the call's
        // expression. This is safe because the local is written only once by the allocation below.
        if (passed is not null && source is not null)
        {
            instructions.Insert(0, new CilInstruction(CilOpCodes.Stloc, passed));
            instructions.Insert(0, source is CilLocalVariable held
                ? new CilInstruction(CilOpCodes.Ldloc, held)
                : new CilInstruction(CilOpCodes.Ldarg, source));
        }

        // A release build emits no newobj for a state machine local. The local would be null without one.
        foreach (var local in declaredHere)
        {
            instructions.Insert(0, new CilInstruction(CilOpCodes.Stloc, local));
            instructions.Insert(0, new CilInstruction(CilOpCodes.Newobj, Constructor(machine)));
        }

        instructions.CalculateOffsets();
    }

    private static bool PassesByReference(CilInstruction instruction, TypeDefinition machine)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) return false;
        if (instruction.Operand is not IMethodDescriptor callee) return false;
        if (callee.Signature is not { ParameterTypes.Count: > 0 } signature) return false;

        var last = signature.ParameterTypes[^1];
        if (callee is MethodSpecification { Signature: { } instantiated })
            last = last.InstantiateGenericTypes(new GenericContext(null, instantiated));

        return last is ByReferenceTypeSignature { BaseType: TypeDefOrRefSignature { Type: { } declared } }
               && ReferenceEquals(declared, machine);
    }

    private static CilLocalVariable DeclareLocal(CilMethodBody body, TypeSignature declared)
    {
        return body.Declare(new CilLocalVariable(declared));
    }

    private static MethodDefinition Constructor(TypeDefinition machine)
    {
        return machine.GetConstructor()
               ?? throw new InvalidOperationException(
                   $"'{machine.FullName}' was moved to a reference type without gaining a constructor.");
    }
}
