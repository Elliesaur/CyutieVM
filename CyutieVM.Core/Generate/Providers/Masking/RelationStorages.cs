using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>Chooses the number of storages and returns the relation of each one.</summary>
internal static class RelationStorages
{
    public const string Count = "storages";

    /// <summary>The minimum number of storages a relation is chosen for and the span above it.</summary>
    public const int Least = 2;

    public const int Span = 3;

    public const int Slots = 12;

    /// <summary>The slot that holds the first hoisted value of a storage.</summary>
    public const int HoistedAt = 4;

    public static int Of(FormParameters parameters)
    {
        return parameters.Numbers.TryGetValue(Count, out var stated) ? (int)Math.Max(1, stated) : 1;
    }

    public static long Chosen(WordStream words, FormDescription chosenSoFar)
    {
        var barred = chosenSoFar.Envelope?.BarredStorages ?? [];
        List<long> counts = [.. Enumerable.Range(Least, Span).Select(count => (long)count)];
        var open = counts.Where(count => !barred.Contains((int)count)).ToList();
        if (open.Count == 0) open = counts;

        return open[(int)(words.Next() % (ulong)open.Count)];
    }

    public static int Of(FormDescription description)
    {
        return description.Forms.TryGetValue(Requirement.Masking, out var chosen) ? Of(chosen.Parameters) : 1;
    }

    public static FormParameters Parameters(
        IMaskingForm form, FormParameters chosen, int storage, FormDescription description)
    {
        if (storage < 0 || storage >= Of(chosen))
            throw new EmissionException($"Storage {storage} is past the {Of(chosen)} that this relation is chosen for.");

        if (storage == 0) return chosen;

        var seed = SeededRandom.Hash(unchecked((ulong)chosen.Number(MaskingSites.DerivationDomain)), (ulong)storage);

        return form.Choose(seed, description).Parameters
            .ChangingNumber(MaskingSites.StoredConstant, chosen.Number(MaskingSites.StoredConstant));
    }

    /// <summary>Returns the chosen form of every storage after the first.</summary>
    public static IReadOnlyList<FormChoice> Variants(
        IMaskingForm form, FormChoice chosen, FormDescription description)
    {
        List<FormChoice> variants = [];
        for (var storage = 1; storage < Of(chosen.Parameters); storage++)
            variants.Add(new FormChoice(
                chosen.Requirement, chosen.Form, Parameters(form, chosen.Parameters, storage, description)));

        return variants;
    }
}
