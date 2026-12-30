using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>The parts of the runtime that one virtualized program uses.</summary>
internal sealed record InjectionPlan(
    IReadOnlySet<Opcode> Opcodes,
    IReadOnlySet<int> RuntimeServices,
    IReadOnlySet<int> ExternalIndices)
{
    public static InjectionPlan FromCode(IReadOnlyList<Instruction> code, BoundaryLayout boundary)
    {
        var opcodes = new HashSet<Opcode>();
        var services = new HashSet<int>();
        var externals = new HashSet<int>();

        foreach (var ins in code)
        {
            opcodes.Add(ins.Op);
            if (ins.Op != Opcode.Syscall) continue;

            var index = ins.Dst.Offset;
            if (index >= boundary.FirstExternal)
                externals.Add(index);
            else
                services.Add(index);
        }

        return new InjectionPlan(opcodes, services, externals);
    }
}
