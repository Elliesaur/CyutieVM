using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>The values one slot of the variant uses for its redirections.</summary>
internal sealed class ControlKeys
{
    private const string DomainPurpose = "jump-domain";
    private const string OrdinalPurpose = "jump-ordinal";
    private const string WordPurpose = "jump-key-word";
    private const string EncodePurpose = "jump-key-spell";

    private const ulong OrdinalSpan = 4096;

    private readonly Func<string, ulong> _words;
    private readonly Func<ulong, int, ulong> _derive;
    private readonly KeyWords? _values;
    private readonly bool _isFake;

    private ControlKeys(
        Func<string, ulong> words, Func<ulong, int, ulong> derive, int index, KeyWords? held, bool isFake)
    {
        _words = words;
        _derive = derive;
        Index = index;
        _values = held;
        _isFake = isFake;
    }

    public int Index { get; }

    /// <summary>Gets whether the key is an engine key value read through the Store form.</summary>
    public bool Keyed => _values is not null;

    public ulong Domain => Word(DomainPurpose);

    public int Ordinal => 1 + (int)(Word(OrdinalPurpose) % OrdinalSpan);

    private int KeyWordOrdinal => (int)(Word(WordPurpose) % KeyWords.Offered);

    public static ControlKeys ForSlot(VariantAssignment variant, int slot, SeedWords seed, KeyWords? held)
    {
        return new ControlKeys(purpose => variant.WordFor(Requirement.Control, slot, purpose), seed.Of, 0, held, false);
    }

    /// <summary>Reads the values of the slot a build is emitting. No key is derived at build time.</summary>
    public static ControlKeys Reading(EngineBuild build)
    {
        return new ControlKeys(
            build.WordFor,
            (_, _) => throw new EmissionException(
                "A reader requests its key from the engine at run time and declares none."),
            build.Slot,
            build.Target.Keys,
            false);
    }

    /// <summary>Returns the domain and ordinal under which the engine derives the key of one absolute slot.</summary>
    public static (ulong Domain, int Ordinal) GetDerivation(VariantAssignment variant, int slot)
    {
        return (
            variant.WordFor(Requirement.Control, slot, DomainPurpose),
            1 + (int)(variant.WordFor(Requirement.Control, slot, OrdinalPurpose) % OrdinalSpan));
    }

    public ulong Word(string purpose)
    {
        return _words(purpose);
    }

    /// <summary>Returns the value the engine derives for this slot at run time.</summary>
    public ulong Key()
    {
        return _values is null ? _derive(Domain, Ordinal) : _values.Meant(KeyWordOrdinal) ^ Word(EncodePurpose);
    }

    public ulong Cut(string purpose)
    {
        return _values is null ? Word(purpose) : unchecked(Key() * (Word(purpose) | 1UL));
    }

    public MeaningValue Cut(IEngineTarget target, MeaningValue key, string purpose)
    {
        if (_values is null) return target.Constant(WordMasks.Word, unchecked((long)Word(purpose)));

        return target.Compute(
            MeaningEffect.Multiply,
            WordMasks.Word,
            [key, target.Constant(WordMasks.Word, unchecked((long)(Word(purpose) | 1UL)))]);
    }

    public MeaningValue Read(IEngineTarget target)
    {
        if (_values is null) throw new EmissionException("This slot holds no key word and its key is derived.");

        return target.Compute(
            MeaningEffect.Xor,
            WordMasks.Word,
            [
                _isFake
                    ? target.Constant(WordMasks.Word, unchecked((long)_values.Meant(KeyWordOrdinal)))
                    : _values.Read(target, KeyWordOrdinal),
                target.Constant(WordMasks.Word, unchecked((long)Word(EncodePurpose)))
            ]);
    }
}
