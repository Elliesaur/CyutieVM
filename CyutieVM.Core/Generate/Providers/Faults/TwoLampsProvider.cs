using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
///     Tells by two random words whether a fault walks. They are the same when none does.
/// </summary>
internal sealed class TwoLampsProvider : InlinedFaultsProvider
{
    public const string Name = "two-lamps";

    private const string FirstLamp = ReachableFaults.WalkingLocation;
    private const string SecondLamp = "faultWalkingToo";

    public override string Form => Name;

    protected override ulong Domain => 0x54_57_4F_4C_41_4D_50_53UL;

    public override IKeptWord FlagOf(IEngineTarget target, FormParameters parameters)
    {
        return new Lamps(
            ReachableFaults.StateOf(target, FirstLamp),
            ReachableFaults.StateOf(target, SecondLamp),
            new WordMixer(parameters));
    }

    protected override IKeptWord DeclareFlag(IEngineTarget target, FormParameters parameters)
    {
        return new Lamps(
            target.DeclareState(FirstLamp, Word), target.DeclareState(SecondLamp, Word), new WordMixer(parameters));
    }

    private sealed class Lamps : IKeptWord
    {
        private readonly ApiState _first;
        private readonly ApiState _second;
        private readonly WordMixer _mixer;

        public Lamps(ApiState first, ApiState second, WordMixer mixer)
        {
            _first = first;
            _second = second;
            _mixer = mixer;
        }

        public MeaningValue Read(IEngineTarget target)
        {
            return WordMasks.AnyBitSet(
                target, target.Compute(MeaningEffect.Xor, Word, [target.Read(_first), target.Read(_second)]));
        }

        // The place of the stack differs from run to run. An odd word is never zero.
        public void Write(IEngineTarget target, MeaningValue word)
        {
            var color = _mixer.WriteMix(target, target.Read(_first), target.FrameWord());
            var apart = WordMasks.Either(
                target, _mixer.WriteMix(target, color, target.Constant(Word, 1)), target.Constant(Word, 1));
            target.Write(_first, color);
            target.Write(
                _second,
                target.Compute(MeaningEffect.Xor, Word, [color, WordMasks.Both(target, apart, word)]));
        }
    }
}
