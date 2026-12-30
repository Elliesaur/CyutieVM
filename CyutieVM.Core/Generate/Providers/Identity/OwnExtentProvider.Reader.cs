using System.Globalization;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

internal sealed partial class OwnExtentProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Identity, Write(target, Identities.Locations(build), parameters));
    }

    private EngineApi Write(IEngineTarget target, IReadOnlyList<ApiMethod> locations, FormParameters parameters)
    {
        var laid = target.DeclareState(KeysFlag, Word);
        var initializes = target.DeclareRoutine(StoreKeysRoutine, null, []);
        var placeOf = target.DeclareRoutine(PlaceOfRoutine, Word, [Word]);
        var keyAt = target.DeclareRoutine(KeyAtRoutine, Word, [Word]);
        var family = Identities.Declared(target);

        WriteStoreKeys(target, initializes, laid, WritePieces(target, locations[StoreRoutines.Write], parameters));
        WritePlace(target, placeOf, parameters);
        WriteKeyRead(target, keyAt, initializes, locations[StoreRoutines.Read], parameters);

        WriteValueOf(target, family[IdentityRoutines.Encode], parameters);
        WriteHostObjects(target, family[IdentityRoutines.Decode], parameters);
        WriteHostReference(target, family[IdentityRoutines.IsHostReference], parameters);
        WriteSameType(target, family[IdentityRoutines.HasSameType], keyAt);

        return EngineApi.Empty.Exposing(Identities.DistinguishesReferences, family);
    }

    private static void WriteStoreKeys(
        IEngineTarget target, ApiMethod initializes, ApiState laid, IReadOnlyList<ApiMethod> pieces)
    {
        if (target.Isolates)
        {
            var once = target.DeclareRoutine(StoreKeysOnceRoutine, null, []);
            target.Begin(once);
            foreach (var piece in pieces) target.Call(piece, []);
            target.Return(null);
            target.End();

            target.Begin(initializes);
            target.Once(laid, once);
            target.Return(null);
            target.End();

            return;
        }

        target.Begin(initializes);
        var already = target.Label();
        target.GoToWhen(target.Read(laid), true, already);
        target.Write(laid, target.Constant(Word, 1));
        foreach (var piece in pieces) target.Call(piece, []);

        target.Mark(already);
        target.Return(null);
        target.End();
    }

    private IReadOnlyList<ApiMethod> WritePieces(IEngineTarget target, ApiMethod writes, FormParameters parameters)
    {
        var keys = parameters.Number(KeyRun);
        var types = (int)parameters.Number(Identities.TypeCount);
        List<ApiMethod> pieces = [];
        for (var from = 0; from < types; from += KeysPerPiece)
        {
            var piece = target.DeclareRoutine(PieceNamed(from), null, []);
            target.Begin(piece);
            for (var type = from; type < Math.Min(types, from + KeysPerPiece); type++)
                Identities.Writing(
                    writes,
                    target.Constant(Word, keys + TagFor(type, parameters)),
                    target.Constant(Word, KeyOf(type, parameters)),
                    target);

            target.Return(null);
            target.End();
            pieces.Add(piece);
        }

        return pieces;
    }

    private static string PieceNamed(int from)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{StoreKeysPieceRoutine}{from}");
    }

    private static void WritePlace(IEngineTarget target, ApiMethod placeOf, FormParameters parameters)
    {
        var reference = target.Begin(placeOf)[0];
        target.Return(Lowered(target, reference, parameters));
        target.End();
    }

    private static void WriteKeyRead(
        IEngineTarget target, ApiMethod keyAt, ApiMethod initializes, ApiMethod reads, FormParameters parameters)
    {
        var index = target.Begin(keyAt)[0];
        target.Call(initializes, []);
        target.Return(
            Identities.Reading(
                reads,
                WordMasks.Sum(target, target.Constant(Word, parameters.Number(KeyRun)), index),
                target));

        target.End();
    }

    private static void WriteValueOf(IEngineTarget target, ApiMethod holds, FormParameters parameters)
    {
        var address = target.Begin(holds)[0];
        var places = parameters.Number(NamePlaces);
        var folded = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Xor,
                Word,
                [address, target.Constant(Word, parameters.Number(NameFold))]),
            target.Constant(Word, Identities.Masked(places)));

        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Sum(
                    target,
                    target.Constant(Word, parameters.Number(Identities.ExtentLift)),
                    Identities.WriteRotateLeft(target, folded, parameters.Number(NameRotation), places)),
                WordMasks.AnyBitSet(target, address)));

        target.End();
    }

    private static void WriteHostObjects(IEngineTarget target, ApiMethod held, FormParameters parameters)
    {
        var reference = target.Begin(held)[0];
        var places = parameters.Number(NamePlaces);
        var turn = parameters.Number(NameRotation);

        target.Return(
            WordMasks.Both(
                target,
                target.Compute(
                    MeaningEffect.Xor,
                    Word,
                    [
                        Identities.WriteRotateLeft(
                            target,
                            Lowered(target, reference, parameters),
                            turn == 0 ? 0 : places - turn,
                            places),
                        target.Constant(Word, parameters.Number(NameFold))
                    ]),
                WordMasks.AnyBitSet(target, reference)));

        target.End();
    }

    private static void WriteHostReference(IEngineTarget target, ApiMethod tells, FormParameters parameters)
    {
        var reference = target.Begin(tells)[0];
        target.Return(
            WordMasks.Not(
                target,
                WordMasks.AtMost(
                    target,
                    reference,
                    target.Constant(Word, parameters.Number(Identities.ExtentLift) - 1))));

        target.End();
    }

    private static void WriteSameType(IEngineTarget target, ApiMethod same, ApiMethod keyAt)
    {
        var (reference, type) = target.Begin(same);
        target.Return(
            WordMasks.Same(
                target,
                target.Call(keyAt, [reference])
                ?? throw new EmissionException("A key is an integer and the routine returned none."),
                type));

        target.End();
    }

    private static MeaningValue Lowered(
        IEngineTarget target, MeaningValue name, FormParameters parameters)
    {
        return WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Subtract,
                Word,
                [name, target.Constant(Word, parameters.Number(Identities.ExtentLift))]),
            target.Constant(Word, Identities.Masked(parameters.Number(NamePlaces))));
    }
}
