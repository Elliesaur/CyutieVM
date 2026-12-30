using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal sealed partial class PackedBytesProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Program,
            WriteApi(
                target,
                RecoveredOperations.Locations(build)[StoreRoutines.Read],
                parameters,
                build.WordFor(RecoveryKey)));
    }

    private EngineApi WriteApi(
        IEngineTarget target, ApiMethod reads, FormParameters parameters, ulong key)
    {
        var unlanes = target.DeclareRoutine(UnlaneOperandRoutine, Word, [Word]);
        var recovers = target.DeclareRoutine(RecoverOperationRoutine, Word, [Word]);
        var reaches = target.DeclareRoutine(ReachOperationRoutine, Word, [Word]);
        var shaped = target.DeclareRoutine(ShapeClassRoutine, Word, [Word, Word]);
        var shape = target.DeclareRoutine(OperationShapeRoutine, Word, [Word, Word]);
        var operand = target.DeclareRoutine(OperationOperandRoutine, Word, [Word, Word]);
        var result = target.DeclareRoutine(OperationResultRoutine, Word, [Word]);

        WriteLaneInverse(target, unlanes, parameters);
        WriteRecovering(target, recovers, reads, parameters, key);
        WriteReaching(target, reaches, parameters);
        WriteClass(target, shaped);
        WriteShapeValue(target, shape, unlanes, reads, parameters);
        WriteOperand(target, operand, unlanes, reads, parameters);
        WriteResult(target, result, unlanes, reads, parameters);

        return EngineApi.Empty.Exposing(
            RecoveredOperations.RecoversOperations,
            [recovers, reaches, shape, shaped, operand, result]);
    }

    private static void WriteClass(IEngineTarget target, ApiMethod shaped)
    {
        var (classes, index) = target.Begin(shaped);
        var bits = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [
                Masked(target, index, ProgramNeeds.ClassesPerWord - 1),
                target.Constant(Word, ProgramNeeds.ClassBits)
            ]);

        target.Return(Masked(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [classes, bits]),
            ClassMask));

        target.End();
    }

    private static void WriteShapeValue(
        IEngineTarget target,
        ApiMethod shape,
        ApiMethod unlanes,
        ApiMethod reads,
        FormParameters parameters)
    {
        var (position, index) = target.Begin(shape);
        var at = WordMasks.Sum(
            target,
            Positioned(target, position, parameters, 1),
            Lowered(target, index, ProgramNeeds.ClassIndexBits));

        var carried = StoreSite.Read(target, reads, Classed(target), at);

        target.Return(
            target.Call(unlanes, [carried])
            ?? throw new EmissionException("The lane inverse returns an integer and this routine returned none."));

        target.End();
    }

    private static void WriteResult(
        IEngineTarget target,
        ApiMethod result,
        ApiMethod unlanes,
        ApiMethod reads,
        FormParameters parameters)
    {
        var position = target.Begin(result)[0];
        var at = Positioned(
            target,
            position,
            parameters,
            1 + parameters.Number(ShapeWords) + parameters.Number(Operands));

        var carried = StoreSite.Read(target, reads, Classed(target), at);

        target.Return(
            target.Call(unlanes, [carried])
            ?? throw new EmissionException("The lane inverse returns an integer and this routine returned none."));

        target.End();
    }

    private static void WriteLaneInverse(
        IEngineTarget target, ApiMethod unlanes, FormParameters parameters)
    {
        var stored = target.Begin(unlanes)[0];
        var order = Decoding(parameters).Lanes;
        SortedDictionary<int, long> moved = new();
        for (var lane = 0; lane < Lanes; lane++)
        {
            var distance = (Lane(order, lane) - lane) * LaneWidth;
            moved[distance] = moved.GetValueOrDefault(distance) | (LaneMask << (Lane(order, lane) * LaneWidth));
        }

        MeaningValue? word = null;
        foreach (var (distance, mask) in moved)
        {
            var part = Masked(target, stored, mask);
            if (distance > 0) part = Lowered(target, part, distance);
            else if (distance < 0) part = Raised(target, part, -distance);

            word = word is null ? part : WordMasks.Either(target, word, part);
        }

        target.Return(word);
        target.End();
    }

    private static void WriteRecovering(
        IEngineTarget target, ApiMethod recovers, ApiMethod reads, FormParameters parameters, ulong key)
    {
        var position = target.Begin(recovers)[0];
        var head = StoreSite.Read(target, reads, Classed(target), Positioned(target, position, parameters, 0));

        target.Return(WordMasks.Sum(
            target,
            Masked(target, Lowered(target, head, Decoding(parameters).Head), LaneMask),
            target.Constant(Word, unchecked((long)key))));
        target.End();
    }

    private static void WriteReaching(
        IEngineTarget target, ApiMethod reaches, FormParameters parameters)
    {
        var position = target.Begin(reaches)[0];
        target.Return(WordMasks.Sum(
            target, position, target.Constant(Word, parameters.Number(RecordWords))));

        target.End();
    }

    private static void WriteOperand(
        IEngineTarget target,
        ApiMethod operand,
        ApiMethod unlanes,
        ApiMethod reads,
        FormParameters parameters)
    {
        var (position, index) = target.Begin(operand);
        var at = WordMasks.Sum(
            target,
            Positioned(target, position, parameters, 1 + parameters.Number(ShapeWords)),
            index);

        var carried = StoreSite.Read(target, reads, Classed(target), at);

        target.Return(
            target.Call(unlanes, [carried])
            ?? throw new EmissionException("The lane inverse returns an integer and this routine returned none."));

        target.End();
    }

    private static MeaningValue Classed(IEngineTarget target)
    {
        return target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Constant));
    }

    private static MeaningValue Positioned(
        IEngineTarget target, MeaningValue position, FormParameters parameters, long past)
    {
        return WordMasks.Sum(
            target, target.Constant(Word, parameters.Number(Origin) + past), position);
    }

    private static MeaningValue Masked(IEngineTarget target, MeaningValue value, long mask)
    {
        return WordMasks.Both(target, value, target.Constant(Word, mask));
    }

    private static MeaningValue Lowered(IEngineTarget target, MeaningValue value, long bits)
    {
        return target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, bits)]);
    }

    private static MeaningValue Raised(IEngineTarget target, MeaningValue value, long bits)
    {
        return target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Word, bits)]);
    }
}
