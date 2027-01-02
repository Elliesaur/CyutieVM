using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>
///     Jumps from record to record by a formula that is drawn for each entry. A record does not say who entered it. The
///     way back is the formula backwards.
/// </summary>
internal sealed class HiddenWayBackProvider : RecordChainProvider
{
    public const string Name = "hidden-way-back";

    private const string Rooms = "rooms";
    private const string RoomWidth = "room-width";
    private const string RoomsOnFloor = "rooms-on-a-floor";
    private const string RouteFactor = "route-factor";

    private const string RouteLocation = "recordRoute";
    private const string FindsCaller = "callerOfARecord";

    private const int FirstRoomAt = 32;

    /// <summary>The most rooms a route goes through before it goes on one floor above. It is a power of two.</summary>
    private const long MostRoomsOnFloor = 128;

    public override string Form => Name;

    protected override ulong Domain => 0x57_41_59_42_41_43_4B_31UL;

    protected override string CallerRoutine => FindsCaller;

    // A factor that leaves one when it is divided by four and an odd step reach every room of a floor before the first
    // one again.
    protected override FormParameters Extended(
        FormParameters parameters, RequirementSet set, IReadOnlyList<long> fields, WordStream words)
    {
        var width = Pointing(parameters.Number(RecordSize), set);
        var fitting = parameters.Number(ChainLocations) / width;
        var needed = Math.Min(Math.Min(set.ActivationBound, set.Needed.Nested), fitting - MostRoomsOnFloor);
        var floor = MostRoomsOnFloor;
        while (fitting / floor * floor < Math.Max(needed, 1)) floor >>= 1;

        return WordMixer.Choose(parameters, words)
            .WithNumber(RoomWidth, width)
            .WithNumber(RoomsOnFloor, floor)
            .WithNumber(Rooms, fitting / floor * floor)
            .WithNumber(RouteFactor, unchecked((long)((words.Next() & ~3UL) | 1UL)));
    }

    protected override void WriteCut(
        IEngineTarget target, ApiMethod cuts, IRecordLayout layout, FormParameters parameters)
    {
        var route = target.DeclareState(RouteLocation, Word);
        var rooms = parameters.Number(Rooms);
        var (depth, record, _) = target.Begin(cuts);
        var deeper = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, depth), true, deeper);

        // The place of the stack differs from run to run.
        var drawn = WordMasks.Either(
            target,
            new WordMixer(parameters).WriteMix(target, target.Read(route), target.FrameWord()),
            target.Constant(Word, 1));
        target.Write(route, drawn);
        target.Return(RecordIn(target, FirstOf(target, drawn, parameters), parameters));

        target.Mark(deeper);
        var full = target.Label();
        target.GoToWhen(WordMasks.AtMost(target, target.Constant(Word, rooms), depth), true, full);
        var next = WordMasks.Sum(
            target,
            Times(target, RoomOf(target, record, parameters), parameters.Number(RouteFactor)),
            target.Read(route));
        var floor = WordMasks.Both(target, depth, target.Constant(Word, -parameters.Number(RoomsOnFloor)));
        target.Return(RecordIn(target, WordMasks.Sum(target, floor, OnFloor(target, next, parameters)), parameters));

        target.Mark(full);
        target.Return(target.Constant(Word, parameters.Number(ChainCeiling)));
        target.End();
    }

    // Whoever entered the first room of a floor comes from the floor below. Nobody entered the first room of all.
    protected override ApiMethod DeclareCaller(IEngineTarget target, FormParameters parameters)
    {
        var route = target.States.First(state => string.Equals(state.Name, RouteLocation, StringComparison.Ordinal));
        var caller = target.DeclareRoutine(FindsCaller, Word, [Word]);
        var record = target.Begin(caller)[0];
        var drawn = target.Read(route);
        var room = RoomOf(target, record, parameters);
        var here = OnFloor(target, room, parameters);
        var isFirst = WordMasks.Same(target, here, FirstOf(target, drawn, parameters));
        var floor = target.Compute(
            MeaningEffect.Subtract,
            Word,
            [
                target.Compute(MeaningEffect.Subtract, Word, [room, here]),
                WordMasks.Both(target, isFirst, target.Constant(Word, parameters.Number(RoomsOnFloor)))
            ]);
        var entered = target.Label();
        target.GoToWhen(WordMasks.Clear(target, floor), true, entered);
        target.Return(target.Constant(Word, 0));

        target.Mark(entered);
        var inverse = (long)ZMod64.Inverse((ulong)parameters.Number(RouteFactor));
        var back = Times(target, target.Compute(MeaningEffect.Subtract, Word, [here, drawn]), inverse);
        target.Return(RecordIn(target, WordMasks.Sum(target, floor, OnFloor(target, back, parameters)), parameters));
        target.End();

        return caller;
    }

    private static MeaningValue FirstOf(IEngineTarget target, MeaningValue route, FormParameters parameters)
    {
        return OnFloor(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [route, target.Constant(Word, FirstRoomAt)]),
            parameters);
    }

    private static MeaningValue OnFloor(IEngineTarget target, MeaningValue room, FormParameters parameters)
    {
        return WordMasks.Both(target, room, target.Constant(Word, parameters.Number(RoomsOnFloor) - 1));
    }

    /// <summary>Writes where the record of a room begins.</summary>
    private static MeaningValue RecordIn(IEngineTarget target, MeaningValue room, FormParameters parameters)
    {
        return WordMasks.Sum(
            target,
            Times(target, room, parameters.Number(RoomWidth)),
            target.Constant(Word, parameters.Number(RecordOrigin)));
    }

    // The distance is a whole number of rooms. Such a division is a shift and a product with an inverse.
    private static MeaningValue RoomOf(IEngineTarget target, MeaningValue record, FormParameters parameters)
    {
        var width = parameters.Number(RoomWidth);
        var even = BitOperations.TrailingZeroCount(width);
        var distance = target.Compute(
            MeaningEffect.Subtract, Word, [record, target.Constant(Word, parameters.Number(RecordOrigin))]);

        return Times(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [distance, target.Constant(Word, even)]),
            (long)ZMod64.Inverse((ulong)(width >> even)));
    }

    private static MeaningValue Times(IEngineTarget target, MeaningValue word, long factor)
    {
        return target.Compute(MeaningEffect.Multiply, Word, [word, target.Constant(Word, factor)]);
    }
}
