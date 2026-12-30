using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

internal sealed partial class ExplicitFrameBandProvider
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
        var cursor = target.DeclareState(CursorLocation, Word);
        var depth = target.DeclareState(DepthLocation, Word);
        var laying = HasAddressableRun(parameters) ? target.DeclareState(AddressableLocation, Word) : null;
        var field = target.DeclareRoutine(FieldRoutine, Word, [Word, Word]);
        var findsNext = target.DeclareRoutine(RecordAboveRoutine, Word, [Word, Word, Word]);
        var fits = target.DeclareRoutine(FitsRoutine, Word, [Word, Word]);
        var homes = target.DeclareRoutine(HomesRoutine, Word, [Word, Word]);
        var layPointed = laying is null ? null : target.DeclareRoutine(AddressableRoutine, null, [Word, Word]);
        var family = Activations.Declared(target);
        var values = Activations.DeclaredValues(target);

        WriteField(target, field, parameters);
        WriteStride(target, findsNext, parameters);
        WriteRoom(target, fits, parameters);
        WriteHome(target, homes, parameters);
        if (laying is not null && layPointed is not null)
            WriteAddressable(target, layPointed, locations, laying, parameters);

        WriteEntering(
            target,
            family[ActivationRoutines.Enter],
            field,
            findsNext,
            fits,
            layPointed,
            locations,
            cursor,
            depth,
            parameters);
        WritePassInput(target, family[ActivationRoutines.PassInput], field, homes, locations, cursor);
        WriteTaking(target, family[ActivationRoutines.TakeInput], field, homes, locations, cursor);
        WriteBeginning(target, family[ActivationRoutines.Begin], lands);
        WriteReturnsRoutine(target, family[ActivationRoutines.SetResult], field, locations, cursor, parameters);
        WriteLeaving(target, family[ActivationRoutines.Leave], field, locations, lands, cursor, depth, parameters);
        WriteReturnedRoutine(target, family[ActivationRoutines.TakeResult], field, locations, cursor, parameters);
        WriteLiveRoutine(target, values[ActivationValueRoutines.Read], field, locations, cursor, parameters);
        WriteStoreValue(target, values[ActivationValueRoutines.Write], field, locations, cursor, parameters);
        WriteAddressing(target, values[ActivationValueRoutines.Address], field, locations, cursor, parameters);

        return EngineApi.Empty
            .Exposing(Activations.ActivationRecords, family)
            .Exposing(Activations.ActivationValues, values);
    }

    private static void WriteField(IEngineTarget target, ApiMethod field, FormParameters parameters)
    {
        var (record, word) = target.Begin(field);
        target.Return(
            WordMasks.Sum(
                target,
                WordMasks.Sum(target, record, word),
                target.Constant(Word, parameters.Number(BandOrigin))));

        target.End();
    }

    private static void WriteStride(IEngineTarget target, ApiMethod findsNext, FormParameters parameters)
    {
        var (record, size, depth) = target.Begin(findsNext);
        var gap = target.Constant(Word, parameters.Number(RecordGap));
        var none = WordMasks.Not(target, WordMasks.AnyBitSet(target, depth));
        var above = WordMasks.Sum(target, WordMasks.Sum(target, record, size), gap);
        target.Return(
            WordMasks.Either(
                target,
                WordMasks.Both(target, target.Constant(Word, First(parameters)), none),
                WordMasks.Both(target, above, WordMasks.Not(target, none))));

        target.End();
    }

    private static long First(FormParameters parameters)
    {
        return NotionalRecord + parameters.Number(ReservedLow) + parameters.Number(RecordGap);
    }

    private static void WriteRoom(IEngineTarget target, ApiMethod fits, FormParameters parameters)
    {
        var (record, size) = target.Begin(fits);
        var top = WordMasks.Sum(
            target,
            WordMasks.Sum(target, record, size),
            target.Constant(Word, parameters.Number(BandOrigin)));

        target.Return(
            WordMasks.AtMost(
                target, top, target.Constant(Word, parameters.Number(Activations.Ceiling) - 1)));

        target.End();
    }

    private static void WriteHome(IEngineTarget target, ApiMethod homes, FormParameters parameters)
    {
        var (program, input) = target.Begin(homes);
        var placed = parameters.Number(Activations.InputHomes);
        var stride = target.Constant(Word, parameters.Number(InputStride));
        var mask = target.Constant(Word, placed - 1);
        var within = WordMasks.AtMost(target, input, mask);

        var stepped = target.Compute(
            MeaningEffect.Multiply, Word, [program, target.Constant(Word, parameters.Number(InputFold))]);

        var turned = WordMasks.Both(target, WordMasks.Sum(target, input, stepped), mask);
        var permuted = WordMasks.Sum(
            target,
            target.Constant(Word, parameters.Number(InputBase)),
            target.Compute(MeaningEffect.Multiply, Word, [turned, stride]));

        var beyond = target.Compute(
            MeaningEffect.Subtract, Word, [input, target.Constant(Word, placed)]);

        var over = WordMasks.Sum(
            target,
            target.Constant(Word, parameters.Number(OverflowBase)),
            target.Compute(MeaningEffect.Multiply, Word, [beyond, stride]));

        target.Return(
            WordMasks.Either(
                target,
                WordMasks.Both(target, permuted, within),
                WordMasks.Both(target, over, WordMasks.Not(target, within))));

        target.End();
    }

    private static void WriteEntering(
        IEngineTarget target,
        ApiMethod enters,
        ApiMethod field,
        ApiMethod findsNext,
        ApiMethod fits,
        ApiMethod? layPointed,
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor,
        ApiState nesting,
        FormParameters parameters)
    {
        var (size, returnTo, pointed) = target.Begin(enters);
        var holding = target.Read(cursor);
        var depth = target.Read(nesting);

        var width = Take(target, field, locations, holding, ExtentAt, parameters);
        var next = target.Call(findsNext, [holding, width, depth])
                   ?? throw new EmissionException("The beginning of a record is an integer and this routine returned none.");

        var room = target.Call(fits, [next, size])
                   ?? throw new EmissionException("The room for a record is an integer and this routine returned none.");

        var deeper = WordMasks.Sum(target, depth, target.Constant(Word, 1));
        var within = WordMasks.AtMost(
            target, deeper, target.Constant(Word, parameters.Number(Activations.ActivationBound)));

        var pointsFrom = Take(target, field, locations, holding, PointsToAt, parameters);
        var pointsTo = WordMasks.Sum(target, pointsFrom, pointed);
        var pointable = WordMasks.AtMost(
            target, pointsTo, target.Constant(Word, parameters.Number(AddressableRunSize)));

        var over = target.Label();
        target.GoToWhen(
            WordMasks.Both(target, WordMasks.Both(target, room, within), pointable), false, over);

        Put(target, field, locations, next, ReturnAt, returnTo, parameters);
        Put(target, field, locations, next, SavedAt, holding, parameters);
        Put(target, field, locations, next, ExtentAt, size, parameters);
        Put(target, field, locations, next, PointsFromAt, pointsFrom, parameters);
        Put(target, field, locations, next, PointsToAt, pointsTo, parameters);

        // The positions of the entered activation read as zero until it writes them.
        if (layPointed is not null) target.Call(layPointed, [pointsFrom, pointed]);

        var preserved = (int)parameters.Number(Activations.Preserved);
        var from = parameters.Number(PreservedFrom);
        for (var at = 0; at < preserved; at++)
        {
            var held = Activations.ReadingStored(
                locations, LifetimeClass.Temporary, target.Constant(Word, from + at), target, enters, Activations.Site(target, target.Constant(Word, at)));

            Activations.WritingStored(
                locations,
                LifetimeClass.Activation,
                At(target, field, next, target.Constant(Word, parameters.Number(PreservedAt) + at)),
                held,
                target, enters, Activations.Site(target, target.Constant(Word, at)));
        }

        target.Write(nesting, deeper);
        target.Write(cursor, next);

        target.Return(null);

        target.Mark(over);
        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.End();
    }

    private static void WriteAddressable(
        IEngineTarget target,
        ApiMethod findsNext,
        IReadOnlyList<ApiMethod> locations,
        ApiState laying,
        FormParameters parameters)
    {
        var (start, size) = target.Begin(findsNext);
        var end = WordMasks.Sum(target, start, size);
        var origin = target.Constant(Word, parameters.Number(AddressableOrigin));
        target.Write(laying, start);

        var next = target.Label();
        var done = target.Label();
        target.Mark(next);
        var at = target.Read(laying);
        target.GoToWhen(target.Compare(MeaningRelation.Less, at, end), false, done);
        Activations.Writing(
            locations[StoreRoutines.Write],
            LifetimeClass.Dynamic,
            WordMasks.Sum(target, origin, at),
            target.Constant(Word, 0),
            target);

        target.Write(laying, WordMasks.Sum(target, at, target.Constant(Word, 1)));
        target.GoTo(next);
        target.Mark(done);
        target.Return(null);
        target.End();
    }

    private static void WritePassInput(
        IEngineTarget target,
        ApiMethod passesInput,
        ApiMethod field,
        ApiMethod homes,
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor)
    {
        var (callee, input, word, program) = target.Begin(passesInput);
        var holding = target.Read(cursor);
        var home = target.Call(homes, [callee, input])
                   ?? throw new EmissionException("The home of an input is an integer and this routine returned none.");

        Activations.WritingStored(
            locations,
            LifetimeClass.Activation,
            At(target, field, holding, home),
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
        ApiState cursor)
    {
        var (program, input) = target.Begin(takes);
        var holding = target.Read(cursor);
        var home = target.Call(homes, [program, input])
                   ?? throw new EmissionException("The home of an input is an integer and this routine returned none.");

        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Activation,
                At(target, field, holding, home),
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
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor,
        FormParameters parameters)
    {
        var (result, program) = target.Begin(setsResult);
        var holding = target.Read(cursor);
        var saved = Take(target, field, locations, holding, SavedAt, parameters);
        Activations.WritingStored(
            locations,
            LifetimeClass.Activation,
            At(target, field, saved, target.Constant(Word, parameters.Number(ResultAt))),
            result,
            target,
            setsResult,
            Activations.Site(target, program));

        target.Return(null);
        target.End();
    }

    private static void WriteLeaving(
        IEngineTarget target,
        ApiMethod leaves,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiMethod lands,
        ApiState cursor,
        ApiState nesting,
        FormParameters parameters)
    {
        target.Begin(leaves);
        var holding = target.Read(cursor);
        var returnTo = Take(target, field, locations, holding, ReturnAt, parameters);
        var saved = Take(target, field, locations, holding, SavedAt, parameters);

        var preserved = (int)parameters.Number(Activations.Preserved);
        var from = parameters.Number(PreservedFrom);
        for (var at = 0; at < preserved; at++)
        {
            var held = Activations.ReadingStored(
                locations,
                LifetimeClass.Activation,
                At(target, field, holding, target.Constant(Word, parameters.Number(PreservedAt) + at)),
                target, leaves, Activations.Site(target, target.Constant(Word, at)));

            Activations.WritingStored(
                locations, LifetimeClass.Temporary, target.Constant(Word, from + at), held, target, leaves, Activations.Site(target, target.Constant(Word, at)));
        }

        var depth = target.Read(nesting);
        target.Write(nesting, target.Compute(MeaningEffect.Subtract, Word, [depth, target.Constant(Word, 1)]));
        target.Write(cursor, saved);

        target.Call(lands, [returnTo]);
        target.Return(null);
        target.End();
    }

    private static void WriteReturnedRoutine(
        IEngineTarget target,
        ApiMethod takesResult,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor,
        FormParameters parameters)
    {
        var returnTo = target.Begin(takesResult)[0];
        var holding = target.Read(cursor);
        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Activation,
                At(target, field, holding, target.Constant(Word, parameters.Number(ResultAt))),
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
        ApiState cursor,
        FormParameters parameters)
    {
        var (index, site) = target.Begin(holds);
        var holding = target.Read(cursor);
        target.Return(
            Activations.ReadingStored(
                locations,
                LifetimeClass.Activation,
                Valued(target, field, holding, index, parameters),
                target,
                holds,
                Activations.Site(target, index, site)));

        target.End();
    }

    private static void WriteAddressing(
        IEngineTarget target,
        ApiMethod addresses,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor,
        FormParameters parameters)
    {
        var offset = target.Begin(addresses)[0];
        var holding = target.Read(cursor);
        var from = Take(target, field, locations, holding, PointsFromAt, parameters);
        target.Return(
            WordMasks.Sum(
                target,
                WordMasks.Sum(target, target.Constant(Word, parameters.Number(AddressableOrigin)), from),
                offset));

        target.End();
    }

    private static void WriteStoreValue(
        IEngineTarget target,
        ApiMethod keeps,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        ApiState cursor,
        FormParameters parameters)
    {
        var (index, word, site) = target.Begin(keeps);
        var holding = target.Read(cursor);
        Activations.WritingStored(
            locations,
            LifetimeClass.Activation,
            Valued(target, field, holding, index, parameters),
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
        return At(
            target,
            field,
            record,
            WordMasks.Sum(
                target, at, target.Constant(Word, parameters.Number(Activations.ValueBase))));
    }

    private static MeaningValue At(
        IEngineTarget target, ApiMethod field, MeaningValue record, MeaningValue offset)
    {
        return target.Call(field, [record, offset])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    private static void Put(
        IEngineTarget target,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue record,
        string at,
        MeaningValue word,
        FormParameters parameters,
        int past = 0)
    {
        Activations.Writing(
            locations[StoreRoutines.Write],
            LifetimeClass.Activation,
            At(target, field, record, target.Constant(Word, parameters.Number(at) + past)),
            word,
            target);
    }

    private static MeaningValue Take(
        IEngineTarget target,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue record,
        string at,
        FormParameters parameters,
        int past = 0)
    {
        return Activations.Reading(
            locations[StoreRoutines.Read],
            LifetimeClass.Activation,
            At(target, field, record, target.Constant(Word, parameters.Number(at) + past)),
            target);
    }
}
