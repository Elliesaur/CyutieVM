using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal sealed partial class ProgramBodiesProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        // A build that does not publish this API fails here before any block is written.
        RecoveredOperations.Locations(build);

        var heads = build.WordFor(PlacedBlocks.Heads);
        build.Publish(
            Requirement.Program,
            PositionReader.Write(
                target, parameters, PlacedBlocks.Numbering(build.Slot, parameters, heads, Name), heads));
    }
}
