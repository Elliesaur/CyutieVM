using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>
///     Seals every part of a request to the host with a number that is used once. The same request never looks the same
///     twice. The result comes back sealed too.
/// </summary>
internal sealed class OneTimeLettersProvider : OneEntryProvider
{
    public const string Name = "one-time-letters";

    /// <summary>The seals of one letter. Each is mixed from the number of the letter.</summary>
    public const long AddressSeal = 1;
    public const long ValueSeal = 2;
    public const long ResultSeal = 3;

    /// <summary>The place of a value is in the low bits of the address. The service is above it.</summary>
    public const int PlaceBits = 8;

    public override string Form => Name;

    protected override ulong Domain => 0x4C_45_54_54_45_52_53_31UL;

    public override WordMixer? SealsOf(FormParameters parameters)
    {
        return new WordMixer(parameters);
    }

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return WordMixer.Choose(parameters, words);
    }

    protected override IHostRequests DeclareRequests(
        IEngineTarget target, ApiMethod entry, FormParameters parameters)
    {
        return new SealedRequests(target, entry, new WordMixer(parameters));
    }

    private sealed class SealedRequests : IHostRequests
    {
        private readonly ApiMethod _entry;
        private readonly WordMixer _mixer;
        private readonly ApiState _letters;

        public SealedRequests(IEngineTarget target, ApiMethod entry, WordMixer mixer)
        {
            _entry = entry;
            _mixer = mixer;
            _letters = target.DeclareState("lettersSent", Boundaries.Word);
        }

        // The place of the stack differs from run to run.
        public MeaningValue Write(IEngineTarget target, long selector, int which, MeaningValue word)
        {
            var letter = _mixer.WriteMix(target, target.Read(_letters), target.FrameWord());
            target.Write(_letters, letter);
            var address = target.Constant(Boundaries.Word, (selector << PlaceBits) | (uint)which);
            var result = target.Call(
                             _entry,
                             [
                                 letter,
                                 Sealed(target, letter, address, AddressSeal),
                                 Sealed(target, letter, word, ValueSeal)
                             ])
                         ?? throw new EmissionException("A service returns an integer and the entry returned none.");

            return Sealed(target, letter, result, ResultSeal);
        }

        private MeaningValue Sealed(IEngineTarget target, MeaningValue letter, MeaningValue word, long seal)
        {
            return target.Compute(
                MeaningEffect.Xor,
                Boundaries.Word,
                [word, _mixer.WriteMix(target, letter, target.Constant(Boundaries.Word, seal))]);
        }
    }
}
