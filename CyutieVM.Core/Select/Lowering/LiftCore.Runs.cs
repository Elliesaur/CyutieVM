using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

// Copies an array literal too long to store element by element from a run of cells that the engine writes.
internal sealed partial class LiftCore
{
    internal int? LiteralWriteIndex { get; set; }

    internal bool CanWriteLiteralRuns =>
        LiteralWriteIndex is not null && Constants is not null && AcceptsLiteralRuns;

    private bool AcceptsLiteralRuns =>
        Reads is null
            ? Accepts.WritesRunsAtOpen
            : Reads.Read(static sources => sources.Engine.Accepts.WritesRunsAtOpen);

    internal void EmitRun(EClassId array, IReadOnlyList<long> cells)
    {
        var number = Constants!.Intern(cells);
        var position = Constants.AddressOf(Geometry.ConstantClassOrigin, number);

        EmitCall(LiteralWriteIndex!.Value, [array, EmitConst(Value.I64(position))]);
    }
}
