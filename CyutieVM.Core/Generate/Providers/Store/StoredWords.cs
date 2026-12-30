using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;

namespace CyutieVM.Core.Generate.Providers.Store;

internal static class StoredWords
{
    private const ulong FirstSpread = 0x867DA2952496A6D9UL;

    private const ulong SecondSpread = 0xD41B3008F5740C9FUL;

    private const ulong EntrySpread = 0xCA8755DF24632905UL;

    private const int EntryShift = 64 - DerivedWords.StoredKeyBits;

    public static MeaningValue Carry(
        IEngineTarget target, SiteRelation relation, MeaningValue word, string routine, MeaningValue? site = null)
    {
        if (!target.RelatesAtSites) return word;

        return target.Relating(
            () => MaskingSites.Mask(
                target, word, Key(target, relation, routine, site) ?? throw Unkeyed(), relation.Parameters, null));
    }

    public static MeaningValue Uncarry(
        IEngineTarget target, SiteRelation relation, MeaningValue carried, string routine, MeaningValue? site = null)
    {
        if (!target.RelatesAtSites) return carried;

        return target.Relating(
            () => MaskingSites.Unmask(
                target, carried, Key(target, relation, routine, site) ?? throw Unkeyed(), relation.Parameters, null));
    }

    /// <summary>
    ///     Converts a value keyed for one routine and site to another key without forming the plain value.
    /// </summary>
    public static MeaningValue Rekeyed(
        IEngineTarget target,
        SiteRelation relation,
        MeaningValue carried,
        string from,
        string to,
        MeaningValue? fromSite = null,
        MeaningValue? toSite = null)
    {
        if (!target.RelatesAtSites || (from == to && fromSite is null && toSite is null)) return carried;

        return target.Relating(
            () => target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [
                    carried,
                    target.Compute(
                        MeaningEffect.Xor,
                        WordMasks.Word,
                        [
                            Key(target, relation, from, fromSite) ?? throw Unkeyed(),
                            Key(target, relation, to, toSite) ?? throw Unkeyed()
                        ])
                ]));
    }

    /// <summary>Writes the key for a routine at one site. When values are not keyed, returns <c>null</c>.</summary>
    public static MeaningValue? Key(
        IEngineTarget target, SiteRelation relation, string routine, MeaningValue? site = null)
    {
        if (!target.RelatesAtSites) return null;

        return relation.Derived.WriteKey(target, relation.Form, relation.Parameters, Entry(target, routine, site));
    }

    /// <summary>Writes the identifier of a site from two values that both sides of a host call know.</summary>
    public static MeaningValue Site(IEngineTarget target, MeaningValue first, MeaningValue? second = null)
    {
        if (first.Lifetime is LifetimeClass.Constant && second is null or { Lifetime: LifetimeClass.Constant })
            return target.Constant(
                WordMasks.Word,
                unchecked((long)(((ulong)first.Bits * FirstSpread) ^ ((ulong)(second?.Bits ?? 0) * SecondSpread))));

        var spread = target.Compute(
            MeaningEffect.Multiply,
            WordMasks.Word,
            [first, target.Constant(WordMasks.Word, unchecked((long)FirstSpread))]);

        return second is null
            ? spread
            : target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [
                    spread,
                    target.Compute(
                        MeaningEffect.Multiply,
                        WordMasks.Word,
                        [second, target.Constant(WordMasks.Word, unchecked((long)SecondSpread))])
                ]);
    }

    private static EmissionException Unkeyed()
    {
        return new EmissionException("A target that relates at sites must key every value.");
    }

    private static MeaningValue Entry(IEngineTarget target, string routine, MeaningValue? site)
    {
        var named = SeededRandom.Hash(0, routine);
        if (site is null || site.Lifetime is LifetimeClass.Constant)
            return target.Constant(
                WordMasks.Word, (long)((((ulong)(site?.Bits ?? 0) ^ named) * EntrySpread) >> EntryShift));

        var spread = target.Compute(
            MeaningEffect.Multiply,
            WordMasks.Word,
            [
                target.Compute(MeaningEffect.Xor, WordMasks.Word, [site, target.Constant(WordMasks.Word, unchecked((long)named))]),
                target.Constant(WordMasks.Word, unchecked((long)EntrySpread))
            ]);

        return target.Compute(
            MeaningEffect.ShiftRight, WordMasks.Word, [spread, target.Constant(WordMasks.Word, EntryShift)]);
    }
}
