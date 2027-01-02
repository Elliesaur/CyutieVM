using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>Keeps temporaries in locations of the host and every other class in cells.</summary>
internal sealed class HostLocalsAndCellsProvider : NamedTemporariesProvider
{
    public const string Name = "host-locals-and-cells";

    public override string Form => Name;

    protected override string KeptIn => "locals-beside-cells";

    protected override ulong Domain => 0x4C_4F_43_41_4C_43_45_4CUL;

    protected override long CountNamed(WordStream words, long temporaries)
    {
        return temporaries;
    }

    protected override int CountSteps(long temporaries)
    {
        return (int)(temporaries / 2);
    }

    protected override ITemporaryWords DeclareTemporaries(
        IEngineTarget target, EngineBuild build, int temporaries, FormParameters parameters)
    {
        return new HostVariables(target, build, temporaries);
    }
}
