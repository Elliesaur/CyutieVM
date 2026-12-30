using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

internal static class PositionReader
{
    private const string RecoverOperationRoutine = "recoversAnOperation";
    private const string ReachOperationRoutine = "reachesAnOperation";

    private const ulong Recognising = 0x52_45_43_4F_47_4E_49_53UL;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    /// <summary>
    ///     Determines whether a Program form can share this reader. The reader depends only on the form's blocks.
    /// </summary>
    public static bool Serves(string form)
    {
        return form is ProgramBodiesProvider.Name or FragmentedBlocksProvider.Name
            or ForwardThreadedBlocksProvider.Name;
    }

    public static EngineApi Write(
        IEngineTarget target, FormParameters parameters, IReadOnlyList<long> numbering, ulong heads)
    {
        var recovers = target.DeclareRoutine(RecoverOperationRoutine, Word, [Word]);
        var reaches = target.DeclareRoutine(ReachOperationRoutine, Word, [Word]);

        var received = target.Begin(recovers)[0];
        var held = target.Label();
        var unheld = target.Label();
        List<(long Number, EngineLabel Lands)> arms = [];
        foreach (var number in numbering) arms.Add((number, held));

        new DispatchTree(new WordStream(heads, Recognising)).Write(target, received, arms, unheld);
        target.Mark(unheld);
        PlacedBlocks.Refuse(target);
        target.Mark(held);
        target.Return(received);
        target.End();

        PlacedBlocks.WriteReaching(target, reaches, parameters, numbering);

        return EngineApi.Empty.Exposing(RecoveredOperations.RecoversOperations, [recovers, reaches]);
    }
}
