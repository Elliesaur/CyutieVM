using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Registers;

internal static class RegisterAssigner
{
    public static RegisterAllocation Assign(
        IReadOnlyList<ENode> schedule,
        IReadOnlyDictionary<EClassId, ENode> choices,
        RegisterLayout layout,
        CallConvention? ownConvention = null,
        bool isEntryMethod = false,
        int addressTakenSlotCount = 0,
        int loneArgumentCount = 0)
    {
        if (ownConvention is null)
            return AssignLone(schedule, loneArgumentCount, layout);

        var cells = ownConvention.SpillSlotCount - addressTakenSlotCount;
        var (file, pinned) = isEntryMethod
            ? EntryFile(schedule, layout, cells)
            : ConventionFile(schedule, ownConvention, layout, cells);

        var placed = RegisterFileAndCellsProvider.PlaceOverSchedule(
            schedule, ValueProducers(schedule), pinned, LastUse(schedule, choices), Clobbering(schedule), file);

        // LiftCore.ReserveAddressTakenSlots has claimed the top cells of the band. Growing into them would alias two
        // values.
        if (placed is null)
            throw new UnsupportedIlException(null,
                $"Method needs more than {cells} spill/preserve slots ({ownConvention.SpillSlotCount} total in the shared band, " +
                $"{addressTakenSlotCount} already reserved for ldloca/ldarga address-taken slots); this compiler "
                + $"targets bounded methods.");

        return new RegisterAllocation
        {
            Registers = placed.Registers,
            SpillSlots = placed.Cells,
            PreserveSlots = placed.PreserveCells,
            SavesAtCall = placed.PreservedAt
        };
    }

    private static RegisterAllocation AssignLone(
        IReadOnlyList<ENode> schedule, int argumentCount, RegisterLayout layout)
    {
        var maxParamReg = argumentCount;
        var pinned = new Dictionary<ENode, byte>();
        foreach (var node in schedule)
            if (node.Op == ENodeOp.Param)
            {
                maxParamReg = Math.Max(maxParamReg, node.Aux + 1);
                pinned[node] = (byte)(node.Aux + 1);
            }

        var file = new RegisterFileInfo { Allocatable = layout.Allocatable, SeededArguments = maxParamReg };
        var placed = RegisterFileAndCellsProvider.PlacePacked(schedule, ValueProducers(schedule), pinned, file);
        if (placed is null)
            throw new UnsupportedIlException(null,
                "More than the available registers are live; a lone method compiled without a convention cannot "
                + "spill.");

        return new RegisterAllocation { Registers = placed.Registers };
    }

    private static (RegisterFileInfo File, Dictionary<ENode, byte> Pinned) EntryFile(
        IReadOnlyList<ENode> schedule, RegisterLayout layout, int cells)
    {
        var maxParamReg = 0;
        var pinned = new Dictionary<ENode, byte>();
        foreach (var node in schedule)
            if (node.Op == ENodeOp.Param)
            {
                var seeded = layout.EntryArgument(node.Aux);
                pinned[node] = seeded;
                maxParamReg = Math.Max(maxParamReg, seeded);
            }

        return (
            new RegisterFileInfo
            {
                Allocatable = layout.Allocatable, SeededArguments = maxParamReg, Cells = cells
            },
            pinned);
    }

    private static (RegisterFileInfo File, Dictionary<ENode, byte> Pinned) ConventionFile(
        IReadOnlyList<ENode> schedule, CallConvention convention, RegisterLayout layout, int cells)
    {
        var withheld = new HashSet<byte>(layout.Reserved);
        foreach (var (reg, _) in convention.CalleeSaved)
            withheld.Add(reg);

        var pinned = new Dictionary<ENode, byte>();
        foreach (var node in schedule)
        {
            if (node.Op != ENodeOp.Param) continue;
            // AsmResolver gives this an index of -1. It reaches here when an instance method is compiled standalone
            // with no receiver bound.
            if (node.Aux < 0)
                throw new UnsupportedIlException(null,
                    "standalone instance method reads 'this' with no bound receiver");
            if (node.Aux >= convention.Arguments.Count)
                throw new UnsupportedIlException(null,
                    $"argument {node.Aux} has no home because this method's convention places only "
                    + $"{convention.Arguments.Count}.");

            var loc = convention.Arguments[node.Aux];
            if (loc.Kind != LocationKind.Register) continue;
            pinned[node] = loc.Register;
            withheld.Add(loc.Register);
        }

        return (
            new RegisterFileInfo { Allocatable = layout.Allocatable, Withheld = withheld, Cells = cells },
            pinned);
    }

    private static HashSet<ENode> ValueProducers(IReadOnlyList<ENode> schedule)
    {
        var holding = new HashSet<ENode>();
        foreach (var node in schedule)
            if (node.Op.ProducesValue())
                holding.Add(node);

        return holding;
    }

    private static HashSet<ENode> Clobbering(IReadOnlyList<ENode> schedule)
    {
        var clobbering = new HashSet<ENode>();
        foreach (var node in schedule)
            if (node.Op is ENodeOp.Call or ENodeOp.CallVirt)
                clobbering.Add(node);

        return clobbering;
    }

    private static Dictionary<ENode, int> LastUse(IReadOnlyList<ENode> schedule,
        IReadOnlyDictionary<EClassId, ENode> choices)
    {
        var lastUse = new Dictionary<ENode, int>();
        for (var i = 0; i < schedule.Count; i++)
        {
            foreach (var child in schedule[i].Children)
                if (choices.TryGetValue(child, out var producer))
                    lastUse[producer] = i;

            if (schedule[i].Op != ENodeOp.SelectOnCompare) continue;
            if (!choices.TryGetValue(schedule[i].Children[0], out var condition)) continue;
            if (condition.Op != ENodeOp.Cmp) continue;

            foreach (var child in condition.Children)
                if (choices.TryGetValue(child, out var operand))
                    lastUse[operand] = i;
        }

        return lastUse;
    }
}
