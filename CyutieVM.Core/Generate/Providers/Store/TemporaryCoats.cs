using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>
///     Puts another mask on a temporary each time it is read or written if the Masking form asks for it. The mask is
///     kept beside the word.
/// </summary>
internal sealed class TemporaryCoats
{
    private const string NewestCoat = "newestCoat";
    private const string CoatOf = "coatOf";

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly Dictionary<ApiState, ApiState> _coats = [];
    private readonly ApiState? _newest;
    private readonly long _factor;
    private readonly long _step;

    private TemporaryCoats(IEngineTarget target, EngineBuild build, IReadOnlyList<ApiState> temporaries)
    {
        if (!MaskingSites.MaskingOf(build.Description).Recoats) return;

        var parameters = build.Description.Of(Requirement.Masking).Parameters;
        _factor = parameters.Number(NewCoatProvider.CoatFactor);
        _step = parameters.Number(NewCoatProvider.CoatStep);
        _newest = target.DeclareState(NewestCoat, Word);
        foreach (var words in temporaries)
            _coats[words] = words.Locations is { } locations
                ? target.DeclareExtent(CoatOf + words.Name, Word, locations)
                : target.DeclareState(CoatOf + words.Name, Word);
    }

    public static TemporaryCoats Over(
        IEngineTarget target, EngineBuild build, IReadOnlyList<ApiState> temporaries)
    {
        return new TemporaryCoats(target, build, temporaries);
    }

    public MeaningValue Read(IEngineTarget target, ApiState words, MeaningValue? at = null)
    {
        var stored = target.Read(words, at);
        if (!_coats.TryGetValue(words, out var coats)) return stored;

        var word = Xored(target, stored, target.Read(coats, at));
        Write(target, words, word, at);

        return word;
    }

    public void Write(IEngineTarget target, ApiState words, MeaningValue word, MeaningValue? at = null)
    {
        if (_newest is null || !_coats.TryGetValue(words, out var coats))
        {
            target.Write(words, word, at);

            return;
        }

        // The word depends on the run and on what ran before. So does the next coat.
        var mixed = Xored(target, target.Read(_newest), word);
        var coat = target.Compute(
            MeaningEffect.Add,
            Word,
            [
                target.Compute(MeaningEffect.Multiply, Word, [mixed, target.Constant(Word, _factor)]),
                target.Constant(Word, _step)
            ]);
        target.Write(_newest, coat);
        target.Write(coats, coat, at);
        target.Write(words, Xored(target, word, coat), at);
    }

    private static MeaningValue Xored(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Xor, Word, [left, right]);
    }
}
