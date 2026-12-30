using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adds to each async state machine the cell that refers to its saved activation record.</summary>
internal static class MachineRecord
{
    private const string StateMachineInterface = "IAsyncStateMachine";

    private const string RecordField = "<>r__record";

    private const int FinishedState = -2;

    private static readonly ConditionalWeakTable<TypeDefinition, Fields> Marked = new();

    private static readonly ConditionalWeakTable<TypeDefinition, object> Unread = new();

    public static void Mark(ModuleDefinition module)
    {
        foreach (var machine in module.GetAllTypes().Where(type => IsMachine(type) && Awaits(type)))
        {
            if (StateOf(machine) is not { } state)
            {
                Unread.AddOrUpdate(machine, machine);

                continue;
            }

            var record = new FieldDefinition(RecordField, FieldAttributes.Assembly, module.CorLibTypeFactory.Int64);
            machine.Fields.Add(record);
            Marked.AddOrUpdate(machine, new Fields(record, state));
        }
    }

    public static MachineCells? CellsOf(MethodDefinition method, IReadOnlyDictionary<TypeDefinition, TypeShape> shapes)
    {
        if (MachineOf(method) is not { } machine) return null;

        if (Unread.TryGetValue(machine, out _))
            throw new MeaningLiftRefusal(
                $"The state machine '{machine.FullName}' marks no one state field finished and nothing says when it "
                + "finishes.");

        if (!Marked.TryGetValue(machine, out var fields)) return null;

        if (!shapes.TryGetValue(machine, out var shape))
            throw new MeaningLiftRefusal($"The state machine '{machine.FullName}' has no layout in this compile.");

        return new MachineCells(
            shape.Layout.FieldOffset(fields.Record.Name!), shape.Layout.FieldOffset(fields.State.Name!));
    }

    private static TypeDefinition? MachineOf(MethodDefinition method)
    {
        if (StateMachineResumption.IsResumption(method))
            return method.Signature?.ParameterTypes is [TypeDefOrRefSignature { Type: TypeDefinition machine }, ..]
                ? machine
                : null;

        return method.IsStatic ? null : method.DeclaringType;
    }

    private static bool IsMachine(TypeDefinition type)
    {
        return type.Interfaces.Any(implemented => implemented.Interface?.Name == StateMachineInterface);
    }

    // Finds the state field by the -2 written to it on every finishing path because a level below has renamed the
    // field.
    private static FieldDefinition? StateOf(TypeDefinition machine)
    {
        HashSet<FieldDefinition> written = [];
        foreach (var body in machine.Methods.Select(method => method.CilMethodBody).OfType<CilMethodBody>())
        {
            var code = body.Instructions;
            for (var at = 1; at < code.Count; at++)
                if (code[at] is { OpCode.Code: CilCode.Stfld, Operand: FieldDefinition field }
                    && field.DeclaringType == machine
                    && field.Signature?.FieldType.ElementType == ElementType.I4
                    && code[at - 1].IsLdcI4()
                    && code[at - 1].GetLdcI4Constant() == FinishedState)
                    written.Add(field);
        }

        return written.Count == 1 ? written.First() : null;
    }

    private static bool Awaits(TypeDefinition machine)
    {
        return machine.Methods.Any(method => method.CilMethodBody?.Instructions.Any(instruction =>
            instruction.Operand is IMethodDescriptor { Name.Value: "AwaitOnCompleted" or "AwaitUnsafeOnCompleted" })
            ?? false);
    }

    private sealed class Fields
    {
        public Fields(FieldDefinition record, FieldDefinition state)
        {
            Record = record;
            State = state;
        }

        public FieldDefinition Record { get; }

        public FieldDefinition State { get; }
    }
}
