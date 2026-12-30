using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

internal sealed partial class SeparateResultRecordsProvider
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
        var stack = Stacked(parameters)
            ? target.DeclareExtent(StackRun, Word, (int)parameters.Number(StackSlots))
            : null;

        var result = Stacked(parameters) ? null : target.DeclareState(ResultLocation, Word);
        var field = target.DeclareRoutine(FieldRoutine, Word, [Word, Word]);
        var cuts = target.DeclareRoutine(CutsRoutine, Word, [Word, Word, Word]);
        var fits = target.DeclareRoutine(FitsRoutine, Word, [Word, Word]);
        var ends = target.DeclareRoutine(EndsRoutine, Word, [Word]);
        var homes = target.DeclareRoutine(HomesRoutine, Word, [Word, Word]);
        var family = Activations.Declared(target);
        var values = Activations.DeclaredValues(target);

        WriteField(target, field);
        WriteCut(target, cuts, parameters);
        WriteRoom(target, fits, parameters);
        WriteEnd(target, ends, parameters);
        WriteHome(target, homes, parameters);
        Activations.WriteEntering(
            target, family[ActivationRoutines.Enter], field, cuts, fits, locations, taken, running, parameters);
        WritePassInput(target, family[ActivationRoutines.PassInput], field, homes, locations, running);
        WriteTaking(target, family[ActivationRoutines.TakeInput], field, homes, locations, running);
        WriteBeginning(target, family[ActivationRoutines.Begin], lands);
        WriteReturnsRoutine(target, family[ActivationRoutines.SetResult], locations, taken, result, stack, parameters);
        Activations.WriteLeaving(
            target, family[ActivationRoutines.Leave], field, ends, locations, lands, taken, running, parameters);
        WriteReturnedRoutine(
            target, family[ActivationRoutines.TakeResult], locations, taken, result, stack, parameters);
        WriteLiveRoutine(target, values[ActivationValueRoutines.Read], field, locations, running, parameters);
        WriteStoreValue(target, values[ActivationValueRoutines.Write], field, locations, running, parameters);
        WriteAddressing(target, values[ActivationValueRoutines.Address], running, parameters);

        return EngineApi.Empty
            .Exposing(Activations.ActivationRecords, family)
            .Exposing(Activations.ActivationValues, values);
    }

    private static void WriteField(IEngineTarget target, ApiMethod field)
    {
        var (record, word) = target.Begin(field);
        target.Return(WordMasks.Sum(target, record, word));
        target.End();
    }

    private static void WriteCut(IEngineTarget target, ApiMethod cuts, FormParameters parameters)
    {
        var (depth, record, size) = target.Begin(cuts);
        var none = WordMasks.Not(target, WordMasks.AnyBitSet(target, depth));
        var above = WordMasks.Sum(target, record, size);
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
        var (program, input) = target.Begin(homes);
        var moved = WordMasks.Sum(
            target,
            input,
            target.Compute(
                MeaningEffect.Multiply, Word, [program, target.Constant(Word, parameters.Number(InputFold))]));

        var folded = WordMasks.Both(
            target, moved, target.Constant(Word, parameters.Number(Activations.InputHomes) - 1));

        target.Return(
            WordMasks.Sum(
                target,
                target.Constant(Word, parameters.Number(InputBase)),
                target.Compute(
                    MeaningEffect.Multiply,
                    Word,
                    [folded, target.Constant(Word, parameters.Number(InputStride))])));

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
        var (callee, input, word, program) = target.Begin(passesInput);
        var current = target.Read(running);
        var home = target.Call(homes, [callee, input])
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
        var home = target.Call(homes, [program, input])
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
        IReadOnlyList<ApiMethod> locations,
        ApiState taken,
        ApiState? returned,
        ApiState? stack,
        FormParameters parameters)
    {
        var (result, program) = target.Begin(setsResult);
        var depth = target.Read(taken);
        var at = stack is not null ? Cell(target, depth, parameters) : depth;
        var held = StoreSite.Relate(
            target,
            locations[StoreRoutines.Write],
            LifetimeClass.Dynamic,
            at,
            result,
            setsResult,
            Activations.Site(target, program));

        if (stack is not null)
            target.Write(stack, held, at);
        else if (returned is not null)
            target.Write(returned, held);

        target.Return(null);
        target.End();
    }

    private static bool Stacked(FormParameters parameters)
    {
        return parameters.Choice(Activations.PassesResult) == OwnStack;
    }

    private static MeaningValue Cell(IEngineTarget target, MeaningValue count, FormParameters parameters)
    {
        return WordMasks.Both(target, count, target.Constant(Word, parameters.Number(StackSlots) - 1));
    }

    private static void WriteReturnedRoutine(
        IEngineTarget target,
        ApiMethod takesResult,
        IReadOnlyList<ApiMethod> locations,
        ApiState taken,
        ApiState? result,
        ApiState? stack,
        FormParameters parameters)
    {
        var returnTo = target.Begin(takesResult)[0];
        var above = WordMasks.Sum(target, target.Read(taken), target.Constant(Word, 1));
        var at = stack is not null ? Cell(target, above, parameters) : above;
        var held = stack is not null ? target.Read(stack, at) : result is not null ? target.Read(result) : null;
        if (held is not null)
            target.Return(
                StoreSite.Unmask(
                    target,
                    locations[StoreRoutines.Write],
                    LifetimeClass.Dynamic,
                    at,
                    held,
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
