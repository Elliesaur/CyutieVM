using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Readiness;

/// <summary>Breaks the key of a part off in its lock. The engine keeps no key once every part is open.</summary>
internal sealed class BrokenKeyProvider : SeparateKeysProvider
{
    public const string Name = "broken-key";

    public override string Form => Name;

    protected override ulong Domain => 0x42_52_4F_4B_45_4E_4B_59UL;

    protected override FormParameters Mixed(FormParameters parameters, WordStream words)
    {
        return WordMixer.Choose(parameters, words);
    }

    protected override IKeptKeys DeclareKeys(IEngineTarget target, string name, FormParameters parameters)
    {
        return new BrokenKeys(
            target.DeclareExtent(name, Word, Staged(parameters)),
            target.DeclareExtent(name + "Halves", Word, Staged(parameters)),
            new WordMixer(parameters));
    }
}
