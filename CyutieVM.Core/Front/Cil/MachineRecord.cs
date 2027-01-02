using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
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

    private static readonly ConditionalWeakTable<TypeDefinition, FieldDefinition> Marked = new();

    public static void Mark(ModuleDefinition module)
    {
        foreach (var machine in module.GetAllTypes().Where(type => IsMachine(type) && Awaits(type)))
        {
            var record = new FieldDefinition(RecordField, FieldAttributes.Assembly, module.CorLibTypeFactory.Int64);
            machine.Fields.Add(record);
            Marked.AddOrUpdate(machine, record);
        }
    }

    public static MachineCells? CellsOf(MethodDefinition method, IReadOnlyDictionary<TypeDefinition, TypeShape> shapes)
    {
        if (MachineOf(method) is not { } machine || !Marked.TryGetValue(machine, out var record)) return null;

        return shapes.TryGetValue(machine, out var shape)
            ? new MachineCells(shape.Layout.FieldOffset(record.Name!))
            : throw new MeaningLiftRefusal($"The state machine '{machine.FullName}' has no layout in this compile.");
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

    private static bool Awaits(TypeDefinition machine)
    {
        return machine.Methods.Any(method => method.CilMethodBody?.Instructions.Any(instruction =>
            instruction.Operand is IMethodDescriptor { Name.Value: "AwaitOnCompleted" or "AwaitUnsafeOnCompleted" })
            ?? false);
    }
}
