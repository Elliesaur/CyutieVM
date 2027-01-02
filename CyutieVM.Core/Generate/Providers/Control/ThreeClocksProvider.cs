using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
///     Keeps the next operation on three clocks. Each shows what is left of the position after its own number of hours
///     and has turned a random number of times.
/// </summary>
internal sealed class ThreeClocksProvider : TurnedNameProvider
{
    public const string Name = "three-clocks";

    private const string HoursOf = "clock-hours-";

    private const int TurnBits = 24;
    private const int WordBits = 64;

    /// <summary>The product of any three of these primes is past the 64 bits of a word.</summary>
    private static readonly long[] Hours =
    [
        4194319, 4194329, 4194353, 4194371, 4194389, 4194397, 4194403, 4194409,
        4194419, 4194433, 4194439, 4194451, 4194493, 4194503, 4194511, 4194523
    ];

    public override string Form => Name;

    protected override ulong Domain => 0x54_48_52_45_45_43_4C_4BUL;

    protected override FormParameters Extended(FormParameters parameters, WordStream words)
    {
        var left = Hours.ToList();
        for (var clock = 0; clock < ClockPosition.Clocks; clock++)
        {
            var at = (int)(words.Next() % (ulong)left.Count);
            parameters = parameters.WithNumber(HoursOf + clock, left[at]);
            left.RemoveAt(at);
        }

        return WordMixer.Choose(parameters, words);
    }

    protected override IKeptWord DeclarePosition(
        IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        return new ClockPosition(
            target,
            new WordMixer(parameters),
            [.. Enumerable.Range(0, ClockPosition.Clocks).Select(clock => parameters.Number(HoursOf + clock))]);
    }

    protected override IKeptWord KeptAt(
        IReadOnlyList<ApiMethod> position, ApiState roles, FormParameters parameters)
    {
        return new RoutinePosition(position);
    }

    private sealed class ClockPosition : IKeptWord
    {
        public const int Clocks = 3;

        private readonly WordMixer _mixer;
        private readonly IReadOnlyList<long> _hours;
        private readonly ApiState[] _clocks;
        private readonly ApiState _turns;

        public ClockPosition(IEngineTarget target, WordMixer mixer, IReadOnlyList<long> hours)
        {
            _mixer = mixer;
            _hours = hours;
            _turns = target.DeclareState("clockTurns", Redirections.Word);
            _clocks =
            [
                .. Enumerable.Range(0, Clocks).Select(clock => target.DeclareState($"clock{clock}", Redirections.Word))
            ];
        }

        // The position is a number whose digits count ones, hours of the first clock and hours of the first two. No
        // step is past 64 bits.
        public MeaningValue Read(IEngineTarget target)
        {
            var (first, second, third) = (_hours[0], _hours[1], _hours[2]);
            var ones = Left(target, target.Read(_clocks[0]), first);
            var middle = Divided(target, target.Read(_clocks[1]), ones, first, second);
            var rest = Divided(target, target.Read(_clocks[2]), ones, first, third);
            var last = Divided(target, rest, middle, second, third);

            return WordMasks.Sum(
                target, ones, Times(target, WordMasks.Sum(target, middle, Times(target, last, second)), first));
        }

        // The place of the stack differs from run to run.
        public void Write(IEngineTarget target, MeaningValue position)
        {
            var turns = _mixer.WriteMix(target, target.Read(_turns), target.FrameWord());
            target.Write(_turns, turns);
            for (var clock = 0; clock < Clocks; clock++)
            {
                var times = target.Compute(
                    MeaningEffect.ShiftRight,
                    Redirections.Word,
                    [
                        Times(target, turns, (2L * clock) + 1),
                        target.Constant(Redirections.Word, WordBits - TurnBits)
                    ]);
                target.Write(
                    _clocks[clock],
                    WordMasks.Sum(
                        target, Left(target, position, _hours[clock]), Times(target, times, _hours[clock])));
            }
        }

        /// <summary>Writes what is left of a number without its last digit after a division by another clock.</summary>
        private static MeaningValue Divided(
            IEngineTarget target, MeaningValue value, MeaningValue digit, long by, long hours)
        {
            var less = target.Compute(
                MeaningEffect.Subtract,
                Redirections.Word,
                [
                    WordMasks.Sum(
                        target, Left(target, value, hours), target.Constant(Redirections.Word, 2 * hours)),
                    digit
                ]);

            return Left(target, Times(target, less, InverseOf(by, hours)), hours);
        }

        private static MeaningValue Left(IEngineTarget target, MeaningValue value, long hours)
        {
            return target.Compute(
                MeaningEffect.Remainder, Redirections.Word, [value, target.Constant(Redirections.Word, hours)]);
        }

        private static MeaningValue Times(IEngineTarget target, MeaningValue value, long factor)
        {
            return target.Compute(
                MeaningEffect.Multiply, Redirections.Word, [value, target.Constant(Redirections.Word, factor)]);
        }

        // The power that is two less than a prime is the inverse.
        private static long InverseOf(long value, long hours)
        {
            return (long)BigInteger.ModPow(value, hours - 2, hours);
        }
    }
}
