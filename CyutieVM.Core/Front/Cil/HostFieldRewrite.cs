using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Marks each load of an object field that only ever holds a host object to pass the value to the host as it is.
/// </summary>
internal sealed class HostFieldRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var bodies = module.GetAllTypes().SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody).OfType<CilMethodBody>().ToList();

        var held = HostOnlyFields(module, bodies, context.IsLibrary);
        if (held.Count == 0) return;

        var mark = HostObjectMark.HeldBy(module);
        foreach (var body in bodies)
        {
            var instructions = body.Instructions;
            var marked = false;
            for (var at = instructions.Count - 1; at >= 0; at--)
            {
                if (instructions[at] is not
                    {
                        OpCode.Code: CilCode.Ldfld or CilCode.Ldsfld, Operand: FieldDefinition field
                    }
                    || !held.Contains(field))
                    continue;

                instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Call, mark));
                marked = true;
            }

            if (marked) body.SizeBranches();
        }
    }

    // Fields that only the program writes and never takes the address of. Every store is null or an object from a
    // framework constructor.
    private static HashSet<FieldDefinition> HostOnlyFields(
        ModuleDefinition module, List<CilMethodBody> bodies, bool library)
    {
        HashSet<FieldDefinition> held = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var field in type.Fields)
            if (field.Signature?.FieldType.IsTypeOf("System", "Object") == true
                && !(library && (field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly)))
                held.Add(field);

        foreach (var body in bodies)
        {
            if (!body.Instructions.Any(instruction => instruction.Operand is FieldDefinition field
                                                      && held.Contains(field)))
                continue;

            var stack = LiftedBody.Of(body).Stack;
            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not FieldDefinition field || !held.Contains(field)) continue;

                switch (instruction.OpCode.Code)
                {
                    case CilCode.Ldflda or CilCode.Ldsflda:
                        held.Remove(field);
                        break;

                    case CilCode.Stfld or CilCode.Stsfld
                        when stack.Producers(instruction, 0) is not { Count: > 0 } producers
                             || !producers.All(IsHostMade):
                        held.Remove(field);
                        break;
                }
            }
        }

        return held;
    }

    private static bool IsHostMade(CilInstruction producer)
    {
        return producer.OpCode.Code == CilCode.Ldnull
               || (producer is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor marked }
                   && HostObjectMark.IsHeld(marked))
               || (producer is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor constructor }
                   && OwnDefinitions.FindMethod(constructor) is null
                   && !DelegateShape.IsDelegateConstructor(constructor));
    }
}
