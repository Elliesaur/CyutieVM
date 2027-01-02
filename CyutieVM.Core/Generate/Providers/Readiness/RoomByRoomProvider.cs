using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>
///     Makes the key of a part from its own key and from what was in the part opened before it. One wrong bit anywhere
///     spoils everything behind it.
/// </summary>
internal sealed class RoomByRoomProvider : SeparateKeysProvider
{
    public const string Name = "room-by-room";

    private const string ContentLocation = "readinessContent";

    public override string Form => Name;

    protected override ulong Domain => 0x52_4F_4F_4D_42_59_52_4DUL;

    public override ulong KeyBehind(ulong key, IReadOnlyList<byte> opened, int before, FormParameters parameters)
    {
        var content = opened.Count == 0 ? 0 : AlgorithmClones.Digested(opened, before);

        return new WordMixer(parameters).Mix(key, content) | 1UL;
    }

    protected override FormParameters Mixed(FormParameters parameters, WordStream words)
    {
        return WordMixer.Choose(parameters, words);
    }

    protected override ApiState DeclareContent(IEngineTarget target)
    {
        return target.DeclareState(ContentLocation, Word);
    }

    protected override MeaningValue WriteKeyBehind(
        IEngineTarget target, MeaningValue key, MeaningValue content, FormParameters parameters)
    {
        return WordMasks.Either(
            target, new WordMixer(parameters).WriteMix(target, key, content), target.Constant(Word, 1));
    }
}
