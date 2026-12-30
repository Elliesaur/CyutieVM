using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal sealed partial class BlockClosuresProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        // This call fails a build that lacks the API before any block is written.
        RecoveredOperations.Locations(build);

        build.Publish(
            Requirement.Program,
            WriteApi(
                target,
                parameters,
                PlacedBlocks.Numbering(build.Slot, parameters, build.WordFor(PlacedBlocks.Heads), Name)));
    }

    private EngineApi WriteApi(
        IEngineTarget target, FormParameters parameters, IReadOnlyList<long> numbering)
    {
        var links = (int)parameters.Number(PlacedBlocks.Blocks);
        List<ApiMethod> chain = [];
        for (var link = 0; link < links; link++)
            chain.Add(target.DeclareRoutine($"{BlockAt}{link}", Word, [Word]));

        var recovers = target.DeclareRoutine(RecoverOperationRoutine, Word, [Word]);
        var reaches = target.DeclareRoutine(ReachOperationRoutine, Word, [Word]);

        for (var link = 0; link < links; link++)
            WriteLink(target, chain, link, numbering[link]);

        var position = target.Begin(recovers)[0];
        target.Return(
            target.Call(chain[0], [position])
            ?? throw new EmissionException("A link returns a block and this chain returned none."));

        target.End();

        PlacedBlocks.WriteReaching(target, reaches, parameters, numbering);

        return EngineApi.Empty.Exposing(
            RecoveredOperations.RecoversOperations, [recovers, reaches]);
    }

    private static void WriteLink(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> chain,
        int link,
        long numbered)
    {
        var position = target.Begin(chain[link])[0];
        var own = target.Compare(
            MeaningRelation.Equal, position, target.Constant(Word, numbered));

        var found = target.Label();
        target.GoToWhen(own, true, found);

        if (link + 1 < chain.Count)
            target.Return(
                target.Call(chain[link + 1], [position])
                ?? throw new EmissionException("A link returns a block and the one after it returned none."));
        else
            PlacedBlocks.Refuse(target);

        target.Mark(found);
        target.Return(target.Constant(Word, numbered));
        target.End();
    }
}
