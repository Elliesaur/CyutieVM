using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

// The places the numbers in the arrays have in a run.
internal sealed partial class IlTarget
{
    private readonly HashSet<ApiState> _scattered = [];
    private CellScatter? _scatter;

    /// <summary>Says where the numbers in the arrays are. Call this before any array is declared.</summary>
    public void PlaceCells(CellPlaces places, ulong seed)
    {
        _scatter = CellScatter.Create(this, places, seed);
    }

    /// <summary>
    ///     Finishes every access that indexes an array itself. It has to follow the isolation of the entries because
    ///     that reads and replaces the instructions of each site.
    /// </summary>
    public void PlaceSites()
    {
        if (_scatter is null) return;

        foreach (var site in _sites)
        {
            if (!_scattered.Contains(site.State)) continue;
            if (site.Written[^1].OpCode.Code is not (CilCode.Ldelem_I8 or CilCode.Stelem_I8)) continue;

            var index = site.Written[2].OpCode.Code == CilCode.Conv_I ? site.Written[2] : site.Written[1];
            var code = site.Method.CilMethodBody!.Instructions;
            code.InsertRange(code.IndexOf(index) + 1, Scattering());
        }

        _scatter.AddOpening(
            Initialising().CilMethodBody!.Instructions, _supplied.GetValueOrDefault(RunWord.Named));
    }

    private bool Scatters(MeaningType type)
    {
        return _scatter is not null && type is { Bits: 64, IsFloating: false, IsReference: false };
    }

    private IEnumerable<CilInstruction> Scattering()
    {
        return _scatter?.Places() ?? [];
    }
}
