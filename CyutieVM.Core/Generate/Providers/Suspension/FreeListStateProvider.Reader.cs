using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Suspension;

internal sealed partial class FreeListStateProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Suspension,
            Write(target, ActivationAccess.Of(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        ActivationAccess access,
        FormParameters parameters)
    {
        var locations = access.Locations;
        // A free list shared by entries that run at once could give one slot to two of them. Isolated entries claim a
        // slot by an exchange.
        var isolated = target.Isolates;
        var fresh = isolated ? null : target.DeclareState(FreshLocation, Word);
        var top = isolated ? null : target.DeclareState(TopLocation, Word);
        var free = isolated ? null : target.DeclareExtent(FreeRun, Word, Outstanding(parameters));
        var claims = isolated ? target.DeclareExchanged(ClaimRun, Outstanding(parameters)) : null;
        var hint = isolated ? target.DeclareExchanged(ClaimHint, 1) : null;
        var references = target.DeclareClaimedRun(
            ReferenceRun, MeaningType.Reference, (int)parameters.Number(Suspensions.ReferenceLocations));

        var names = target.DeclareRoutine(NamesRoutine, Word, [Word, Word]);
        var slot = target.DeclareRoutine(SlotInRoutine, Word, [Word]);
        var position = target.DeclareRoutine(PositionInRoutine, Word, [Word]);
        var place = target.DeclareRoutine(PlaceOfRoutine, Word, [Word]);
        var sits = target.DeclareRoutine(SitsRoutine, Word, [Word, Word]);
        var referenceSits = target.DeclareRoutine(ReferenceSitsRoutine, Word, [Word, Word]);
        var takes = isolated
            ? target.DeclareRoutine(StopsAtRoutine, Word, [Word, Word])
            : target.DeclareRoutine(TakesRoutine, Word, []);

        var claiming = isolated ? target.DeclareRoutine(ClaimsFromRoutine, Word, [Word, Word]) : null;

        var family = Suspensions.Declared(target);
        var (resumption, completion) = Suspensions.DeclareInterfaces(target);

        WriteNaming(target, names, parameters);
        WriteSlot(target, slot, parameters);
        WritePosition(target, position, parameters);
        WritePlace(target, place, parameters);
        WriteWordLocation(target, sits, parameters);
        WriteReferenceLocation(target, referenceSits, parameters);
        if (claims is not null)
        {
            WriteStoppingAt(target, takes, names, locations, parameters);
            WriteClaiming(target, claiming!, takes, claims, hint!, parameters);
            WriteClaimedStopping(target, family[SuspensionRoutines.Stop], claiming!, hint!);
        }
        else
        {
            WriteTake(target, takes, fresh!, top!, free!, parameters);
            WriteStopping(target, family[SuspensionRoutines.Stop], names, takes, locations, parameters);
        }

        WriteSaveRoutine(target, family[SuspensionRoutines.Save], sits, locations);
        WriteRecovering(target, family[SuspensionRoutines.Recover], sits, locations);
        WriteContains(target, family[SuspensionRoutines.SaveReference], referenceSits, references);
        WriteHostObjects(target, family[SuspensionRoutines.RecoverReference], referenceSits, references);
        WriteResuming(
            target, family[SuspensionRoutines.Resume], sits, position, access, locations, CountValues(parameters),
            parameters);
        if (claims is not null)
            WriteClaimedFree(
                target, family[SuspensionRoutines.Free], sits, referenceSits, locations, references, claims,
                parameters);
        else
            WriteFree(
                target, family[SuspensionRoutines.Free], sits, referenceSits, locations, references, top!, free!,
                parameters);
        WritePassedInterface(target, family[SuspensionRoutines.Resumption], resumption);
        WritePassedInterface(target, family[SuspensionRoutines.Completion], completion);

        return EngineApi.Empty.Exposing(Suspensions.Resumable, family);
    }

    private static void WriteNaming(IEngineTarget target, ApiMethod names, FormParameters parameters)
    {
        var (slotNumber, positionNumber) = target.Begin(names);
        var bits = parameters.Number(PositionBits);
        var low = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Xor, Word, [positionNumber, target.Constant(Word, parameters.Number(PositionFold))]),
            target.Constant(Word, Suspensions.Masked(bits)));

        var high = target.Compute(
            MeaningEffect.ShiftLeft,
            Word,
            [
                WordMasks.Both(
                    target,
                    target.Compute(
                        MeaningEffect.Xor, Word,
                        [slotNumber, target.Constant(Word, parameters.Number(SlotFold))]),
                    target.Constant(Word, Suspensions.Masked(Places - bits))),
                target.Constant(Word, bits)
            ]);

        target.Return(
            target.Compute(
                MeaningEffect.Multiply,
                Word,
                [
                    Suspensions.WriteRotateLeft(target, WordMasks.Either(target, low, high), parameters.Number(Rotation)),
                    target.Constant(Word, parameters.Number(NameFactor))
                ]));

        target.End();
    }

    private static void WriteSlot(IEngineTarget target, ApiMethod slot, FormParameters parameters)
    {
        var suspension = target.Begin(slot)[0];
        target.Return(SlotOf(target, suspension, parameters));
        target.End();
    }

    private static void WritePosition(IEngineTarget target, ApiMethod position, FormParameters parameters)
    {
        var suspension = target.Begin(position)[0];
        target.Return(PositionOf(target, suspension, parameters));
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

    private static void WriteWordLocation(IEngineTarget target, ApiMethod sits, FormParameters parameters)
    {
        var (suspension, word) = target.Begin(sits);
        target.Return(Cell(target, SlotOf(target, suspension, parameters), word, parameters));
        target.End();
    }

    private static void WriteReferenceLocation(
        IEngineTarget target, ApiMethod sits, FormParameters parameters)
    {
        var (suspension, index) = target.Begin(sits);
        target.Return(
            WordMasks.Sum(
                target,
                target.Compute(
                    MeaningEffect.Multiply,
                    Word,
                    [
                        SlotOf(target, suspension, parameters),
                        target.Constant(Word, parameters.Number(ReferenceWidth))
                    ]),
                index));

        target.End();
    }

    private static void WriteTake(
        IEngineTarget target,
        ApiMethod takes,
        ApiState fresh,
        ApiState top,
        ApiState free,
        FormParameters parameters)
    {
        target.Begin(takes);
        var unlisted = target.Label();
        var none = target.Label();
        var listed = target.Read(top);
        target.GoToWhen(WordMasks.AnyBitSet(target, listed), false, unlisted);

        var below = target.Compute(MeaningEffect.Subtract, Word, [listed, target.Constant(Word, 1)]);
        target.Write(top, below);
        target.Return(target.Read(free, below));

        target.Mark(unlisted);
        var made = target.Read(fresh);
        target.GoToWhen(
            WordMasks.AtMost(target, made, target.Constant(Word, parameters.Number(Suspensions.Outstanding) - 1)), false, none);

        target.Write(fresh, WordMasks.Sum(target, made, target.Constant(Word, 1)));
        target.Return(made);

        target.Mark(none);
        target.Return(target.Constant(Word, parameters.Number(Suspensions.Outstanding)));
        target.End();
    }

    private static void WriteStopping(
        IEngineTarget target,
        ApiMethod stops,
        ApiMethod names,
        ApiMethod takes,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var resumeAt = target.Begin(stops)[0];
        var full = target.Label();
        var slot = target.Call(takes, [])
                   ?? throw new EmissionException("A take returns a slot and this one returned none.");

        target.GoToWhen(
            WordMasks.Same(target, slot, target.Constant(Word, parameters.Number(Suspensions.Outstanding))), true, full);

        Suspensions.Writing(
            locations[StoreRoutines.Write],
            Cell(target, slot, target.Constant(Word, parameters.Number(Suspensions.ClaimAt)), parameters),
            target.Constant(Word, parameters.Number(Suspensions.ClaimValue)),
            target);

        target.Return(
            target.Call(names, [slot, resumeAt])
            ?? throw new EmissionException("A naming returns an integer and this one returned none."));

        target.Mark(full);
        target.Return(target.Constant(Word, Suspensions.Nothing));
        target.End();
    }

    private static void WriteSaveRoutine(
        IEngineTarget target, ApiMethod keeps, ApiMethod sits, IReadOnlyList<ApiMethod> locations)
    {
        var received = target.Begin(keeps);
        var (suspension, index, word) = received;
        Suspensions.WritingStored(
            locations,
            Sat(target, sits, received),
            word,
            target,
            keeps,
            Activations.Site(target, suspension, index));
        target.Return(null);
        target.End();
    }

    private static void WriteRecovering(
        IEngineTarget target, ApiMethod recovers, ApiMethod sits, IReadOnlyList<ApiMethod> locations)
    {
        var received = target.Begin(recovers);
        var (suspension, index) = received;
        target.Return(
            Suspensions.ReadingStored(
                locations,
                Sat(target, sits, received),
                target,
                recovers,
                Activations.Site(target, suspension, index)));
        target.End();
    }

    private static void WriteContains(
        IEngineTarget target, ApiMethod holds, ApiMethod sits, ApiState references)
    {
        var received = target.Begin(holds);
        var (_, _, reference) = received;
        target.Write(references, reference, Sat(target, sits, received));
        target.Return(null);
        target.End();
    }

    private static void WriteHostObjects(
        IEngineTarget target, ApiMethod held, ApiMethod sits, ApiState references)
    {
        var received = target.Begin(held);
        target.Return(target.Read(references, Sat(target, sits, received)));
        target.End();
    }

    private static void WriteResuming(
        IEngineTarget target,
        ApiMethod resumes,
        ApiMethod sits,
        ApiMethod position,
        ActivationAccess access,
        IReadOnlyList<ApiMethod> locations,
        int kept,
        FormParameters parameters)
    {
        var suspension = target.Begin(resumes)[0];
        var named = target.Call(position, [suspension])
                    ?? throw new EmissionException("A position is an integer and this routine returned none.");

        Suspensions.WriteReentry(
            target,
            access,
            named,
            word => Activations.Uncarried(
                target,
                locations,
                ReadSaved(target, sits, locations, suspension, word, parameters, resumes),
                resumes),
            kept,
            (field, routine, site) => ReadSaved(target, sits, locations, suspension, field, parameters, routine, site));

        target.Return(null);
        target.End();
    }

    private static void WriteFree(
        IEngineTarget target,
        ApiMethod frees,
        ApiMethod sits,
        ApiMethod referenceSits,
        IReadOnlyList<ApiMethod> locations,
        ApiState references,
        ApiState top,
        ApiState free,
        FormParameters parameters)
    {
        var suspension = target.Begin(frees)[0];
        var released = target.Label();
        var held = Suspensions.Reading(
            locations[StoreRoutines.Read], At(target, sits, suspension, parameters.Number(Suspensions.ClaimAt)),
            target);

        target.GoToWhen(
            WordMasks.Same(target, held, target.Constant(Word, parameters.Number(Suspensions.ClaimValue))),
            false,
            released);

        Suspensions.Writing(
            locations[StoreRoutines.Write],
            At(target, sits, suspension, parameters.Number(Suspensions.ClaimAt)),
            target.Constant(Word, 0),
            target);

        var listed = target.Read(top);
        target.Write(free, SlotOf(target, suspension, parameters), listed);
        target.Write(top, WordMasks.Sum(target, listed, target.Constant(Word, 1)));

        target.Mark(released);
        foreach (var which in ReferencePositions(parameters))
            target.Write(
                references,
                target.Constant(MeaningType.Reference, 0),
                At(target, referenceSits, suspension, which));

        target.Return(null);
        target.End();
    }

    private static void WriteStoppingAt(
        IEngineTarget target,
        ApiMethod stopsAt,
        ApiMethod names,
        IReadOnlyList<ApiMethod> locations,
        FormParameters parameters)
    {
        var (slotNumber, resumeAt) = target.Begin(stopsAt);
        Suspensions.Writing(
            locations[StoreRoutines.Write],
            Cell(target, slotNumber, target.Constant(Word, parameters.Number(Suspensions.ClaimAt)), parameters),
            target.Constant(Word, parameters.Number(Suspensions.ClaimValue)),
            target);

        target.Return(
            target.Call(names, [slotNumber, resumeAt])
            ?? throw new EmissionException("A naming returns an integer and this one returned none."));

        target.End();
    }

    private static void WriteClaiming(
        IEngineTarget target,
        ApiMethod claiming,
        ApiMethod stopsAt,
        ApiState claims,
        ApiState hint,
        FormParameters parameters)
    {
        var (slotNumber, resumeAt) = target.Begin(claiming);
        var held = target.Label();
        var none = target.Label();
        target.GoToWhen(
            WordMasks.Same(target, slotNumber, target.Constant(Word, parameters.Number(Suspensions.Outstanding))),
            true,
            none);

        var was = target.Exchange(claims, slotNumber, target.Constant(Word, 0), target.Constant(Word, 1));
        target.GoToWhen(WordMasks.AnyBitSet(target, was), true, held);
        var zero = target.Constant(Word, 0);
        var after = WordMasks.Sum(target, slotNumber, target.Constant(Word, 1));
        target.Exchange(hint, zero, target.Read(hint, zero), after);
        target.Return(
            target.Call(stopsAt, [slotNumber, resumeAt])
            ?? throw new EmissionException("A stop returns its name and this one returned none."));

        target.Mark(held);
        target.Return(
            target.Call(claiming, [WordMasks.Sum(target, slotNumber, target.Constant(Word, 1)), resumeAt])
            ?? throw new EmissionException("A claim returns its name and this one returned none."));

        target.Mark(none);
        target.Return(target.Constant(Word, Suspensions.Nothing));
        target.End();
    }

    private static void WriteClaimedStopping(
        IEngineTarget target, ApiMethod stops, ApiMethod claiming, ApiState hint)
    {
        var resumeAt = target.Begin(stops)[0];
        var found = target.Label();
        var first = target.Call(claiming, [target.Read(hint, target.Constant(Word, 0)), resumeAt])
                    ?? throw new EmissionException("A claim returns its name and this one returned none.");

        target.GoToWhen(
            target.Compare(MeaningRelation.NotEqual, first, target.Constant(Word, Suspensions.Nothing)), true, found);

        target.Return(
            target.Call(claiming, [target.Constant(Word, 0), resumeAt])
            ?? throw new EmissionException("A claim returns its name and this one returned none."));

        target.Mark(found);
        target.Return(first);
        target.End();
    }

    private static void WriteClaimedFree(
        IEngineTarget target,
        ApiMethod frees,
        ApiMethod sits,
        ApiMethod referenceSits,
        IReadOnlyList<ApiMethod> locations,
        ApiState references,
        ApiState claims,
        FormParameters parameters)
    {
        var suspension = target.Begin(frees)[0];
        Suspensions.Writing(
            locations[StoreRoutines.Write],
            At(target, sits, suspension, parameters.Number(Suspensions.ClaimAt)),
            target.Constant(Word, 0),
            target);

        foreach (var which in ReferencePositions(parameters))
            target.Write(
                references,
                target.Constant(MeaningType.Reference, 0),
                At(target, referenceSits, suspension, which));

        target.Exchange(
            claims, SlotOf(target, suspension, parameters), target.Constant(Word, 1), target.Constant(Word, 0));

        target.Return(null);
        target.End();
    }

    private static void WritePassedInterface(IEngineTarget target, ApiMethod hands, ApiShape face)
    {
        var suspension = target.Begin(hands)[0];
        target.Return(target.Instance(face, [suspension]));
        target.End();
    }

    private static MeaningValue SlotOf(IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        var bits = parameters.Number(PositionBits);
        var turned = Suspensions.WriteRotateLeft(
            target, Unmultiplied(target, name, parameters), Places - parameters.Number(Rotation));

        return WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Xor,
                Word,
                [
                    target.Compute(MeaningEffect.ShiftRight, Word, [turned, target.Constant(Word, bits)]),
                    target.Constant(Word, parameters.Number(SlotFold))
                ]),
            target.Constant(Word, Suspensions.Masked(Places - bits)));
    }

    private static MeaningValue Unmultiplied(IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.Multiply, Word, [name, target.Constant(Word, parameters.Number(NameInverse))]);
    }

    private static MeaningValue PositionOf(
        IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        var bits = parameters.Number(PositionBits);
        var turned = Suspensions.WriteRotateLeft(
            target, Unmultiplied(target, name, parameters), Places - parameters.Number(Rotation));

        return target.Compute(
            MeaningEffect.Xor,
            Word,
            [
                WordMasks.Both(target, turned, target.Constant(Word, Suspensions.Masked(bits))),
                target.Constant(Word, parameters.Number(PositionFold))
            ]);
    }

    private static MeaningValue Cell(
        IEngineTarget target, MeaningValue slot, MeaningValue place, FormParameters parameters)
    {
        return WordMasks.Sum(
            target,
            WordMasks.Sum(
                target,
                target.Constant(Word, parameters.Number(CellsOrigin)),
                target.Compute(
                    MeaningEffect.Multiply,
                    Word,
                    [slot, target.Constant(Word, parameters.Number(Suspensions.RecordWidth))])),
            place);
    }

    private static MeaningValue Sat(
        IEngineTarget target, ApiMethod sits, IReadOnlyList<MeaningValue> received)
    {
        return target.Call(sits, [received[0], received[1]])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    private static MeaningValue At(
        IEngineTarget target, ApiMethod sits, MeaningValue name, long place)
    {
        return target.Call(sits, [name, target.Constant(Word, place)])
               ?? throw new EmissionException("A location is an integer and this routine returned none.");
    }

    private static MeaningValue ReadSaved(
        IEngineTarget target,
        ApiMethod sits,
        IReadOnlyList<ApiMethod> locations,
        MeaningValue name,
        int field,
        FormParameters parameters,
        ApiMethod routine,
        MeaningValue? site = null)
    {
        return Suspensions.ReadingStored(
            locations, At(target, sits, name, Suspensions.PlaceOf(field, parameters)), target, routine, site);
    }

    private static long[] ReferencePositions(FormParameters parameters)
    {
        return
        [
            parameters.Number(Suspensions.ResultAt),
            parameters.Number(Suspensions.ContinuationAt),
            parameters.Number(Suspensions.StateAt)
        ];
    }
}
