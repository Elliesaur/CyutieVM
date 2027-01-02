using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

internal abstract partial class DynamicRecordProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Suspension,
            Write(
                target,
                ActivationAccess.Of(build),
                Suspensions.Grants(build),
                Suspensions.ExtentOf(build.Description),
                build.Description.Of(Requirement.ExtentAndLifetime).Parameters,
                parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        ActivationAccess access,
        ApiMethod grants,
        IExtentAndLifetimeForm extent,
        FormParameters granted,
        FormParameters parameters)
    {
        var locations = access.Locations;
        (ApiState Head, ApiState Links)? free = target.Isolates ? Pooled(target, parameters) : null;
        var above = target.Isolates
            ? target.DeclareExchanged(AllocatedAbove, 1)
            : target.DeclareState(AllocatedAbove, Word);
        var below = target.Isolates
            ? target.DeclareExchanged(AllocatedBelow, 1)
            : target.DeclareState(AllocatedBelow, Word);

        var names = target.DeclareRoutine(RecordNameRoutine, Word, [Word]);
        var place = target.DeclareRoutine(PlaceOfRoutine, Word, [Word]);
        var field = target.DeclareRoutine(RecordFieldRoutine, Word, [Word, Word]);
        var allocates = target.DeclareRoutine(AllocateRecordRoutine, Word, []);
        var hands = target.DeclareRoutine(AllocateRoutine, null, [Word]);
        var freesRecord = target.DeclareRoutine(FreeRecordRoutine, null, [Word]);

        var family = Suspensions.Declared(target);
        var resumption = Suspensions.DeclareInterface(target);

        DeclareTickets(target, parameters);
        WriteNaming(target, names, parameters);
        WritePlace(target, place, parameters);
        WriteWordLocation(target, field, parameters);
        WriteRecordAllocated(
            target, hands, (above, below), locations[StoreRoutines.Write],
            extent.Bound(LifetimeClass.Dynamic, granted), parameters);
        if (free is { } pool)
        {
            WritePooledAllocate(target, allocates, hands, grants, extent, granted, pool, parameters);
            WritePooledFree(target, freesRecord, pool, parameters);
        }
        else
        {
            WriteAllocateRoutine(target, allocates, hands, grants, extent, granted, parameters);
            WriteRecordReturn(target, freesRecord, grants, extent, granted, parameters);
        }

        WriteStopping(target, family[SuspensionRoutines.Stop], names, allocates, field, locations, parameters);
        WriteSaveRoutine(target, family[SuspensionRoutines.Save], field, locations, parameters);
        WriteRecovering(target, family[SuspensionRoutines.Recover], field, locations, parameters);
        WriteResuming(
            target, family[SuspensionRoutines.Resume], field, access, locations, CountValues(parameters), parameters);
        WriteFree(
            target,
            family[SuspensionRoutines.Free],
            field,
            freesRecord,
            locations,
            parameters);
        WritePassedInterface(target, family[SuspensionRoutines.Resumption], resumption);

        return EngineApi.Empty.Exposing(Suspensions.Resumable, family);
    }

    /// <summary>Declares what a form above this one needs to make its names and seals.</summary>
    protected virtual void DeclareTickets(IEngineTarget target, FormParameters parameters)
    {
    }

    /// <summary>Writes the word a name is folded from. Its low half is the location of the record.</summary>
    protected virtual MeaningValue WriteTicket(IEngineTarget target, MeaningValue record, FormParameters parameters)
    {
        return record;
    }

    /// <summary>Writes the location of the record from the word a name is folded from.</summary>
    protected virtual MeaningValue WriteRecordOf(IEngineTarget target, MeaningValue ticket)
    {
        return ticket;
    }

    /// <summary>Writes where a field is in its record. The length of the run of fields is a power of two.</summary>
    protected virtual MeaningValue WriteSeat(
        IEngineTarget target, MeaningValue name, MeaningValue field, long run, FormParameters parameters)
    {
        return field;
    }

    /// <summary>Writes what seals the word at a position. <c>null</c> means the form seals nothing.</summary>
    protected virtual MeaningValue? WriteSeal(IEngineTarget target, MeaningValue position, FormParameters parameters)
    {
        return null;
    }

    private void WriteNaming(IEngineTarget target, ApiMethod names, FormParameters parameters)
    {
        var record = WriteTicket(target, target.Begin(names)[0], parameters);
        target.Return(
            target.Compute(
                MeaningEffect.Xor,
                Word,
                [
                    Suspensions.WriteRotateLeft(target, record, parameters.Number(Rotation)),
                    target.Constant(Word, parameters.Number(NameFold))
                ]));

        target.End();
    }

    private static void WritePlace(IEngineTarget target, ApiMethod place, FormParameters parameters)
    {
        var slotNumber = target.Begin(place)[0];
        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Sum(
                    target,
                    target.Compute(
                        MeaningEffect.Multiply, Word,
                        [slotNumber, target.Constant(Word, parameters.Number(Suspensions.SaveStep))]),
                    target.Constant(Word, parameters.Number(Suspensions.SaveOrigin))),
                target.Constant(Word, parameters.Number(Suspensions.RecordWidth) - 1)));

        target.End();
    }

    private void WriteWordLocation(IEngineTarget target, ApiMethod field, FormParameters parameters)
    {
        var (suspension, word) = target.Begin(field);
        var seat = WriteSeat(target, suspension, word, parameters.Number(Suspensions.RecordWidth), parameters);
        target.Return(WordMasks.Sum(target, Positioned(target, suspension, parameters), seat));
        target.End();
    }

    private static void WriteAllocateRoutine(
        IEngineTarget target,
        ApiMethod allocates,
        ApiMethod hands,
        ApiMethod grants,
        IExtentAndLifetimeForm extent,
        FormParameters granted,
        FormParameters parameters)
    {
        target.Begin(allocates);
        WriteAllocatedRecord(target, hands, grants, extent, granted, parameters);
        target.End();
    }

    private static void WriteAllocatedRecord(
        IEngineTarget target,
        ApiMethod hands,
        ApiMethod grants,
        IExtentAndLifetimeForm extent,
        FormParameters granted,
        FormParameters parameters)
    {
        var address = extent.WriteAllocate(
            grants, target.Constant(Word, parameters.Number(Suspensions.RecordWidth)), target, granted);

        var allocated = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, address), true, allocated);
        target.Return(address);

        target.Mark(allocated);
        target.Call(hands, [address]);
        target.Return(address);
    }

    // The Extent form may allocate from either end of its grant. What a collection reads is bounded from both ends.
    private static void WriteRecordAllocated(
        IEngineTarget target,
        ApiMethod hands,
        (ApiState Above, ApiState Below) span,
        ApiMethod write,
        long grantEnd,
        FormParameters parameters)
    {
        var address = target.Begin(hands)[0];
        var start = target.Compute(
            MeaningEffect.Subtract,
            Word,
            [address, target.Constant(Word, parameters.Number(DynamicOrigin))]);

        var end = WordMasks.Sum(
            target, start, target.Constant(Word, parameters.Number(Suspensions.RecordWidth)));

        var above = target.Compute(
            MeaningEffect.Subtract, Word, [end, target.Constant(Word, parameters.Number(RecordsFrom))]);

        var below = target.Compute(MeaningEffect.Subtract, Word, [target.Constant(Word, grantEnd), start]);

        // Without isolation only a record that widens the span a collection reads is cleared first.
        var done = target.Label();
        if (!target.Isolates)
        {
            var widens = target.Label();
            target.GoToWhen(Within(target, above, span.Above), false, widens);
            target.GoToWhen(Within(target, below, span.Below), true, done);
            target.Mark(widens);
        }

        WriteRecordCells(target, write, start, parameters);
        WriteRaised(target, span.Above, above);
        WriteRaised(target, span.Below, below);

        target.Mark(done);
        target.Return(null);
        target.End();
    }

    private static MeaningValue Within(IEngineTarget target, MeaningValue reach, ApiState held)
    {
        return target.Compare(MeaningRelation.LessOrEqual, reach, target.Read(held));
    }

    // Raises a location to a value unless it already holds one as high. Isolated entries retry an exchange until no
    // other entry has moved the location in between.
    private static void WriteRaised(IEngineTarget target, ApiState held, MeaningValue value)
    {
        var done = target.Label();
        if (!target.Isolates)
        {
            target.GoToWhen(Within(target, value, held), true, done);
            target.Write(held, value);
            target.Mark(done);

            return;
        }

        var first = target.Constant(Word, 0);
        var again = target.Label();
        target.Mark(again);
        var was = target.Read(held, first);
        target.GoToWhen(target.Compare(MeaningRelation.LessOrEqual, value, was), true, done);
        var swapped = target.Exchange(held, first, was, value);
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, swapped, was), true, again);
        target.Mark(done);
    }

    private static void WriteRecordCells(
        IEngineTarget target, ApiMethod write, MeaningValue start, FormParameters parameters)
    {
        var nothing = target.Constant(Word, 0);
        var width = parameters.Number(Suspensions.RecordWidth);
        for (var place = 0L; place < width; place++)
            Suspensions.Writing(
                write, WordMasks.Sum(target, start, target.Constant(Word, place)), nothing, target);
    }

    private void WriteRecordReturn(
        IEngineTarget target,
        ApiMethod freesRecord,
        ApiMethod grants,
        IExtentAndLifetimeForm extent,
        FormParameters granted,
        FormParameters parameters)
    {
        var suspension = target.Begin(freesRecord)[0];
        extent.WriteRelease(
            grants,
            target.Allocate(RecordOf(target, suspension, parameters)),
            target.Constant(Word, parameters.Number(Suspensions.RecordWidth)),
            target,
            granted);

        target.Return(null);
        target.End();
    }

    private (ApiState Head, ApiState Links) Pooled(IEngineTarget target, FormParameters parameters)
    {
        var records = parameters.Number(RecordRoom);
        var highest = parameters.Number(DynamicOrigin) + parameters.Number(RecordsFrom)
                      + (records * parameters.Number(Suspensions.RecordWidth));
        if (highest > LowHalf)
            throw new EmissionException(
                $"The Suspension form '{Form}' places records up to {highest}. The head of the freed records does not "
                + "fit one value because half a value cannot hold that.");

        return (target.DeclareExchanged(PoolHead, 1), target.DeclareClaimedRun(PoolLinks, Word, (int)records));
    }

    private static void WritePooledAllocate(
        IEngineTarget target,
        ApiMethod allocates,
        ApiMethod hands,
        ApiMethod grants,
        IExtentAndLifetimeForm extent,
        FormParameters granted,
        (ApiState Head, ApiState Links) pool,
        FormParameters parameters)
    {
        target.Begin(allocates);
        var again = target.Label();
        var empty = target.Label();
        var first = target.Constant(Word, 0);

        target.Mark(again);
        var head = target.Read(pool.Head, first);
        var top = WordMasks.Both(target, head, target.Constant(Word, LowHalf));
        target.GoToWhen(target.Compare(MeaningRelation.Equal, top, first), true, empty);

        var below = target.Read(pool.Links, Numbered(target, top, parameters));
        var was = target.Exchange(pool.Head, first, head, WordMasks.Either(target, Counted(target, head), below));
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, was, head), true, again);
        target.Return(target.Allocate(top));

        target.Mark(empty);
        WriteAllocatedRecord(target, hands, grants, extent, granted, parameters);
        target.End();
    }

    private void WritePooledFree(
        IEngineTarget target, ApiMethod freesRecord, (ApiState Head, ApiState Links) pool, FormParameters parameters)
    {
        var suspension = target.Begin(freesRecord)[0];
        var again = target.Label();
        var first = target.Constant(Word, 0);
        var record = RecordOf(target, suspension, parameters);
        var numbered = Numbered(target, record, parameters);

        target.Mark(again);
        var head = target.Read(pool.Head, first);
        target.Write(pool.Links, WordMasks.Both(target, head, target.Constant(Word, LowHalf)), numbered);
        var was = target.Exchange(pool.Head, first, head, WordMasks.Either(target, Counted(target, head), record));
        target.GoToWhen(target.Compare(MeaningRelation.NotEqual, was, head), true, again);
        target.Return(null);
        target.End();
    }

    /// <summary>Writes the number of the record at a location.</summary>
    protected static MeaningValue Numbered(IEngineTarget target, MeaningValue record, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.ShiftRight,
            Word,
            [
                target.Compute(
                    MeaningEffect.Subtract,
                    Word,
                    [record, target.Constant(Word, parameters.Number(DynamicOrigin) + parameters.Number(RecordsFrom))]),
                target.Constant(Word, parameters.Number(AddressShift))
            ]);
    }

    private static MeaningValue Counted(IEngineTarget target, MeaningValue head)
    {
        var half = target.Constant(Word, Half);
        var changes = target.Compute(MeaningEffect.ShiftRight, Word, [head, half]);

        return target.Compute(
            MeaningEffect.ShiftLeft,
            Word,
            [WordMasks.Sum(target, changes, target.Constant(Word, 1)), half]);
    }

    private void WriteStopping(
        IEngineTarget target,
        ApiMethod stops,
        ApiMethod names,
        ApiMethod allocates,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var resumeAt = target.Begin(stops)[0];
        var taken = target.Label();
        var address = target.Call(allocates, [])
                      ?? throw new EmissionException(
                          "The location of a record is an integer and this routine returned none.");

        target.GoToWhen(WordMasks.AnyBitSet(target, address), true, taken);
        target.Return(target.Constant(Word, Suspensions.Nothing));

        target.Mark(taken);
        var name = target.Call(names, [address])
                   ?? throw new EmissionException("A naming returns an integer and this one returned none.");

        WritePlain(
            target,
            locations,
            At(target, field, name, parameters.Number(Suspensions.ClaimAt)),
            target.Constant(Word, parameters.Number(Suspensions.ClaimValue)),
            parameters);

        WritePlain(
            target,
            locations,
            At(target, field, name, parameters.Number(Suspensions.PositionAt)),
            resumeAt,
            parameters);

        target.Return(name);
        target.End();
    }

    private void WriteSaveRoutine(
        IEngineTarget target,
        ApiMethod keeps,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var received = target.Begin(keeps);
        var (suspension, index, word) = received;
        var position = Sat(target, field, received);
        var site = Activations.Site(target, suspension, index);
        if (WriteSeal(target, position, parameters) is { } seal)
            Suspensions.Writing(
                locations[StoreRoutines.Write],
                position,
                Sealed(target, Activations.Uncarried(target, locations, word, keeps, site), seal),
                target);
        else
            Suspensions.WritingStored(locations, position, word, target, keeps, site);

        target.Return(null);
        target.End();
    }

    private void WriteRecovering(
        IEngineTarget target,
        ApiMethod recovers,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var received = target.Begin(recovers);
        var (suspension, index) = received;
        target.Return(
            WriteRead(
                target,
                locations,
                Sat(target, field, received),
                recovers,
                Activations.Site(target, suspension, index),
                parameters));
        target.End();
    }

    private void WriteResuming(
        IEngineTarget target,
        ApiMethod resumes,
        ApiMethod field,
        ActivationAccess access,
        IReadOnlyList<ApiMethod> locations,
        int kept,
        FormParameters parameters)
    {
        var suspension = target.Begin(resumes)[0];
        var place = At(target, field, suspension, parameters.Number(Suspensions.PositionAt));
        var named = Suspensions.Reading(locations[StoreRoutines.Read], place, target);
        if (WriteSeal(target, place, parameters) is { } seal) named = Sealed(target, named, seal);

        Suspensions.WriteReentry(
            target,
            access,
            named,
            word => Activations.Uncarried(
                target,
                locations,
                ReadSaved(target, field, locations, suspension, word, parameters, resumes),
                resumes),
            kept,
            (which, routine, site) =>
                ReadSaved(target, field, locations, suspension, which, parameters, routine, site));

        target.Return(null);
        target.End();
    }

    private void WriteFree(
        IEngineTarget target,
        ApiMethod frees,
        ApiMethod field,
        ApiMethod freesRecord,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var suspension = target.Begin(frees)[0];
        WritePlain(
            target,
            locations,
            At(target, field, suspension, parameters.Number(Suspensions.ClaimAt)),
            target.Constant(Word, 0),
            parameters);

        target.Call(freesRecord, [suspension]);
        target.Return(null);
        target.End();
    }

    private static void WritePassedInterface(IEngineTarget target, ApiMethod hands, ApiShape face)
    {
        var suspension = target.Begin(hands)[0];
        target.Return(target.Instance(face, [suspension]));
        target.End();
    }

    private MeaningValue RecordOf(
        IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        return WriteRecordOf(target, TicketOf(target, name, parameters));
    }

    /// <summary>Writes the word a name was folded from.</summary>
    protected static MeaningValue TicketOf(IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        return Suspensions.WriteRotateLeft(
            target,
            target.Compute(
                MeaningEffect.Xor, Word, [name, target.Constant(Word, parameters.Number(NameFold))]),
            Places - parameters.Number(Rotation));
    }

    private MeaningValue Positioned(
        IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.Subtract,
            Word,
            [RecordOf(target, name, parameters), target.Constant(Word, parameters.Number(DynamicOrigin))]);
    }

    private static MeaningValue Sat(
        IEngineTarget target, ApiMethod field, IReadOnlyList<MeaningValue> received)
    {
        return target.Call(field, [received[0], received[1]])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    private static MeaningValue At(
        IEngineTarget target, ApiMethod field, MeaningValue name, long place)
    {
        return target.Call(field, [name, target.Constant(Word, place)])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    private MeaningValue ReadSaved(
        IEngineTarget target,
        ApiMethod field,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue name,
        int which,
        FormParameters parameters,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return WriteRead(
            target,
            locations,
            At(target, field, name, Suspensions.PlaceOf(which, parameters)),
            routine,
            site,
            parameters);
    }

    // The result is in the stored form of the routine.
    private MeaningValue WriteRead(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue position,
        ApiMethod routine,
        MeaningValue? site,
        FormParameters parameters)
    {
        if (WriteSeal(target, position, parameters) is not { } seal)
            return Suspensions.ReadingStored(locations, position, target, routine, site);

        var kept = Suspensions.Reading(locations[StoreRoutines.Read], position, target);

        return Activations.Stored(target, locations, Sealed(target, kept, seal), routine, site);
    }

    private void WritePlain(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue position,
        MeaningValue word,
        FormParameters parameters)
    {
        var kept = WriteSeal(target, position, parameters) is { } seal ? Sealed(target, word, seal) : word;
        Suspensions.Writing(locations[StoreRoutines.Write], position, kept, target);
    }

    private static MeaningValue Sealed(IEngineTarget target, MeaningValue word, MeaningValue seal)
    {
        return target.Compute(MeaningEffect.Xor, Word, [word, seal]);
    }
}
