using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers;

/// <summary>Keeps a word under a code that is used once. Each write moves on to the next code.</summary>
internal sealed class RollingWord : IKeptWord
{
    private const string CodeSuffix = "Code";

    private readonly WordMixer _mixer;
    private readonly ApiState _code;
    private readonly ApiState _word;

    public RollingWord(IEngineTarget target, WordMixer mixer, string name)
        : this(mixer, target.DeclareState(name + CodeSuffix, WordMasks.Word), target.DeclareState(name, WordMasks.Word))
    {
    }

    private RollingWord(WordMixer mixer, ApiState code, ApiState word)
    {
        _mixer = mixer;
        _code = code;
        _word = word;
    }

    /// <summary>Returns the word that a target already declares under a name.</summary>
    public static RollingWord Find(IEngineTarget target, WordMixer mixer, string name)
    {
        return new RollingWord(mixer, StateOf(target, name + CodeSuffix), StateOf(target, name));
    }

    public MeaningValue Read(IEngineTarget target)
    {
        return target.Compute(MeaningEffect.Xor, WordMasks.Word, [target.Read(_word), target.Read(_code)]);
    }

    /// <summary>Reads the word as two words that a target may keep apart.</summary>
    public MeaningValue ReadApart(IEngineTarget target)
    {
        return target.Split(target.Read(_word), target.Read(_code));
    }

    // The place of the stack differs from run to run.
    public void Write(IEngineTarget target, MeaningValue word)
    {
        var code = WriteNext(target);
        if (target.PartsOf(word) is { Mask: { } mask, Code.Offsets: false } parts)
        {
            // The code goes in before the mask comes off.
            var constant = target.Constant(WordMasks.Word, unchecked((long)parts.Code.Constant));
            word = Xor(target, Xor(target, Xor(target, parts.Masked, code), constant), mask);
        }
        else
        {
            word = Xor(target, word, code);
        }

        target.Write(_word, word);
        target.Write(_code, code);
    }

    /// <summary>Writes the code that the next word is kept under.</summary>
    public MeaningValue WriteNext(IEngineTarget target)
    {
        return _mixer.WriteMix(target, target.Read(_code), target.FrameWord());
    }

    private static MeaningValue Xor(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Xor, WordMasks.Word, [left, right]);
    }

    private static ApiState StateOf(IEngineTarget target, string name)
    {
        return target.States.FirstOrDefault(state => string.Equals(state.Name, name, StringComparison.Ordinal))
               ?? throw new EmissionException($"No word named '{name}' is kept.");
    }
}
