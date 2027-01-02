using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Writes the loop that turns values masked for the build into values masked for the run.</summary>
internal sealed class RunRepaint
{
    private const string BuildWords = "buildWords";
    private const string Repainted = "wordsRepainted";

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly EngineBuild _build;

    public RunRepaint(EngineBuild build)
    {
        _build = build;
    }

    public void Write(IEngineTarget target, LifetimeClass lifetime, long position, int count)
    {
        var chosen = _build.Description.Of(Requirement.Masking).Parameters;
        var form = MaskingSites.MaskingOf(_build.Description);
        var access = _build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations);
        var ports = StorePorts.Behind(access[StoreRoutines.Read])
                    ?? throw new EmissionException("Values are repainted only where a site masks them.");
        var classWord = target.Constant(Word, StoredClasses.Ordinal(lifetime));
        var storage = ports.StorageNamed([classWord, target.Constant(Word, position)])
                      ?? throw new EmissionException($"The storage of {lifetime} {position} is not known.");
        var parameters = RelationStorages.Parameters(form, chosen, storage, _build.Description);

        var words = target.States.FirstOrDefault(state => state.Name == BuildWords)
                    ?? target.DeclareExtent(BuildWords, Word, RelationStorages.Slots);
        var at = target.States.FirstOrDefault(state => state.Name == Repainted)
                 ?? target.DeclareState(Repainted, Word);
        var derived = DerivedWords.FromRuns(words, []);
        derived.Fill(
            target, _build.Api(Requirement.Seed).EntryFor(MaskingSites.DerivesWords), form, parameters);
        var relation = new SiteRelation(form, derived, parameters, _build.Description);

        target.Write(at, target.Constant(Word, position));
        var next = target.Label();
        target.Mark(next);
        WriteOne(target, access, ports, relation, lifetime, target.Read(at));
        target.Write(at, WordMasks.Sum(target, target.Read(at), target.Constant(Word, 1)));
        target.GoToWhen(
            target.Compare(MeaningRelation.Less, target.Read(at), target.Constant(Word, position + count)), true, next);

        for (var slot = 0; slot < RelationStorages.Slots; slot++)
            target.Write(words, target.Constant(Word, 0), target.Constant(Word, slot));
    }

    // The value is carried under the key of a routine and what it means is never formed.
    private static void WriteOne(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> access,
        StorePorts ports,
        SiteRelation relation,
        LifetimeClass lifetime,
        MeaningValue position)
    {
        var classWord = target.Constant(Word, StoredClasses.Ordinal(lifetime));
        var routine = access[StoreRoutines.Write];
        var stored = StorePorts.Calling(target, access[StoreRoutines.Read], [classWord, position])
                     ?? throw new EmissionException("A value is an integer and its location returned none.");
        var carried = target.Relating(
            () => relation.UnmaskedValueAs(
                target,
                lifetime,
                position,
                stored,
                StoredWords.Key(target, ports.Relation, routine.Name)));

        StoreSite.WriteStored(target, routine, classWord, position, carried, routine);
    }
}
