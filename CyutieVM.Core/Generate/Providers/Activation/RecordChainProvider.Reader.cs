using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

internal abstract partial class RecordChainProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Activation,
            Write(target, Activations.Locations(build), Redirections.Landing(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        ApiMethod lands,
        FormParameters parameters)
    {
        var taken = target.DeclareState(TakenLocation, Word);
        var running = target.DeclareState(RunningLocation, Word);
        var field = target.DeclareRoutine(FieldRoutine, Word, [Word, Word]);
        var cuts = target.DeclareRoutine(CutsRoutine, Word, [Word, Word, Word]);
        var fits = target.DeclareRoutine(FitsRoutine, Word, [Word, Word]);
        var ends = target.DeclareRoutine(EndsRoutine, Word, [Word]);
        var homes = target.DeclareRoutine(HomesRoutine, Word, [Word]);
        var family = Activations.Declared(target);
        var values = Activations.DeclaredValues(target);

        var layout = DeclareLayout(target, locations, parameters);
        layout.WriteField(target, field);
        WriteCut(target, cuts, layout, parameters);
        var caller = DeclareCaller(target, parameters);
        WriteRoom(target, fits, parameters);
        WriteEnd(target, ends, parameters);
        WriteHome(target, homes, parameters);
        Activations.WriteEntering(
            target, family[ActivationRoutines.Enter], field, cuts, fits, locations, taken, running, parameters,
            (record, size) => layout.WriteLayout(target, record, size),
            caller is null);
        WritePassInput(target, family[ActivationRoutines.PassInput], field, homes, locations, running);
        WriteTaking(target, family[ActivationRoutines.TakeInput], field, homes, locations, running);
        WriteBeginning(target, family[ActivationRoutines.Begin], lands);
        WriteReturnsRoutine(
            target, family[ActivationRoutines.SetResult], field, ends, locations, running, caller, parameters);
        Activations.WriteLeaving(
            target, family[ActivationRoutines.Leave], field, ends, locations, lands, taken, running, parameters,
            caller is null ? null : record => CallerOf(target, caller, record));
        WriteReturnedRoutine(target, family[ActivationRoutines.TakeResult], field, locations, running, parameters);
        WriteLiveRoutine(target, values[ActivationValueRoutines.Read], field, locations, running, parameters);
        WriteStoreValue(target, values[ActivationValueRoutines.Write], field, locations, running, parameters);
        WriteAddressing(target, values[ActivationValueRoutines.Address], running, parameters);

        return EngineApi.Empty
            .Exposing(Activations.ActivationRecords, family)
            .Exposing(Activations.ActivationValues, values);
    }

    /// <summary>Declares how the values of a record are laid out.</summary>
    protected virtual IRecordLayout DeclareLayout(
        IEngineTarget target, IReadOnlyList<ApiMethod> locations, FormParameters parameters)
    {
        return new StraightLayout();
    }

    /// <summary>
    ///     Writes the routine that returns the record a given one was entered from. <c>null</c> means a record keeps
    ///     that in a field. It returns a position below every record for the first one.
    /// </summary>
    protected virtual ApiMethod? DeclareCaller(IEngineTarget target, FormParameters parameters)
    {
        return null;
    }

    private static MeaningValue CallerOf(IEngineTarget target, ApiMethod caller, MeaningValue record)
    {
        return target.Call(caller, [record])
               ?? throw new EmissionException("A record is an integer and this routine returned none.");
    }

    /// <summary>Writes the routine that returns where the next record is from the depth and the running one.</summary>
    protected virtual void WriteCut(
        IEngineTarget target, ApiMethod cuts, IRecordLayout layout, FormParameters parameters)
    {
        var (depth, record, size) = target.Begin(cuts);
        var none = WordMasks.Not(target, WordMasks.AnyBitSet(target, depth));
        var above = layout.WriteStart(target, WordMasks.Sum(target, record, size));
        target.Return(
            WordMasks.Either(
                target,
                WordMasks.Both(target, target.Constant(Word, parameters.Number(RecordOrigin)), none),
                WordMasks.Both(target, above, WordMasks.Not(target, none))));

        target.End();
    }

    private static void WriteRoom(IEngineTarget target, ApiMethod fits, FormParameters parameters)
    {
        var (record, size) = target.Begin(fits);
        target.Return(
            WordMasks.AtMost(
                target,
                WordMasks.Sum(target, record, size),
                target.Constant(Word, parameters.Number(ChainCeiling))));

        target.End();
    }

    private static void WriteEnd(IEngineTarget target, ApiMethod ends, FormParameters parameters)
    {
        var record = target.Begin(ends)[0];
        target.Return(
            WordMasks.AtMost(
                target, record, target.Constant(Word, parameters.Number(RecordOrigin) - 1)));

        target.End();
    }

    private static void WriteHome(IEngineTarget target, ApiMethod homes, FormParameters parameters)
    {
        var input = target.Begin(homes)[0];
        target.Return(
            WordMasks.Sum(
                target,
                target.Constant(Word, parameters.Number(InputBase)),
                target.Compute(
                    MeaningEffect.Multiply,
                    Word,
                    [input, target.Constant(Word, parameters.Number(InputStride))])));

        target.End();
    }

    private static void WritePassInput(
        IEngineTarget target,
        ApiMethod passesInput,
        ApiMethod field,
        ApiMethod homes,
        IReadOnlyList<ApiMethod> locations,
        ApiState running)
    {
        var (_, input, word, program) = target.Begin(passesInput);
        var current = target.Read(running);
        var home = target.Call(homes, [input])
                   ?? throw new EmissionException("The home of an input is an integer and this routine returned none.");

        Activations.WritingStored(
            locations,
            LifetimeClass.Dynamic,
            Activations.At(target, field, current, home),
            word,
            target, passesInput, Activations.Site(target, program, input));

        target.Return(null);
        target.End();
    }

    private static void WriteTaking(
        IEngineTarget target,
        ApiMethod takes,
        ApiMethod field,
        ApiMethod homes,
        IReadOnlyList<ApiMethod> locations,
        ApiState running)
    {
        var (program, input) = target.Begin(takes);
        var current = target.Read(running);
        var home = target.Call(homes, [input])
                   ?? throw new EmissionException("The home of an input is an integer and this routine returned none.");

        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Dynamic,
                Activations.At(target, field, current, home),
                target,
                takes,
                Activations.Site(target, program, input)));

        target.End();
    }

    private static void WriteBeginning(IEngineTarget target, ApiMethod begins, ApiMethod lands)
    {
        var start = target.Begin(begins)[0];
        target.Call(lands, [start]);
        target.Return(null);
        target.End();
    }

    private static void WriteReturnsRoutine(
        IEngineTarget target,
        ApiMethod setsResult,
        ApiMethod field,
        ApiMethod ends,
        IReadOnlyList<ApiMethod> locations,
        ApiState running,
        ApiMethod? caller,
        FormParameters parameters)
    {
        var (result, program) = target.Begin(setsResult);
        var current = target.Read(running);
        var link = caller is null
            ? Activations.Take(target, field, locations, current, Activations.LinkAt, parameters)
            : CallerOf(target, caller, current);
        var ended = target.Call(ends, [link])
                    ?? throw new EmissionException("An end is an integer and this routine returned none.");

        var mine = Activations.At(target, field, current, target.Constant(Word, parameters.Number(ResultAt)));
        var theirs = Activations.At(target, field, link, target.Constant(Word, parameters.Number(ResultAt)));
        var at = WordMasks.Either(
            target,
            WordMasks.Both(target, mine, ended),
            WordMasks.Both(target, theirs, WordMasks.Not(target, ended)));

        Activations.WritingStored(
            locations, LifetimeClass.Dynamic, at, result, target, setsResult, Activations.Site(target, program));
        target.Return(null);
        target.End();
    }

    private static void WriteReturnedRoutine(
        IEngineTarget target,
        ApiMethod takesResult,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState running,
        FormParameters parameters)
    {
        var returnTo = target.Begin(takesResult)[0];
        var current = target.Read(running);
        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Dynamic,
                Activations.At(target, field, current, target.Constant(Word, parameters.Number(ResultAt))),
                target,
                takesResult,
                Activations.Site(target, returnTo)));

        target.End();
    }

    private static void WriteLiveRoutine(
        IEngineTarget target,
        ApiMethod holds,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState running,
        FormParameters parameters)
    {
        var (index, site) = target.Begin(holds);
        var current = target.Read(running);
        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Dynamic,
                Valued(target, field, current, index, parameters),
                target,
                holds,
                Activations.Site(target, index, site)));

        target.End();
    }

    private static void WriteAddressing(
        IEngineTarget target, ApiMethod addresses, ApiState running, FormParameters parameters)
    {
        var offset = target.Begin(addresses)[0];
        var current = target.Read(running);
        target.Return(
            WordMasks.Sum(
                target,
                WordMasks.Sum(target, current, target.Constant(Word, parameters.Number(RecordSize))),
                offset));

        target.End();
    }

    private static void WriteStoreValue(
        IEngineTarget target,
        ApiMethod keeps,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState running,
        FormParameters parameters)
    {
        var (index, word, site) = target.Begin(keeps);
        var current = target.Read(running);
        Activations.WritingStored(
            locations,
            LifetimeClass.Dynamic,
            Valued(target, field, current, index, parameters),
            word,
            target,
            keeps,
            Activations.Site(target, index, site));

        target.Return(null);
        target.End();
    }

    private static MeaningValue Valued(
        IEngineTarget target,
        ApiMethod field,
        MeaningValue record,
        MeaningValue at,
        FormParameters parameters)
    {
        return Activations.At(
            target,
            field,
            record,
            WordMasks.Sum(
                target, at, target.Constant(Word, parameters.Number(Activations.ValueBase))));
    }
}
