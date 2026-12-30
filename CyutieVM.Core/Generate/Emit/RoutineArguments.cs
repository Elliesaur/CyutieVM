using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

internal static class RoutineArguments
{
    public static void Deconstruct(
        this IReadOnlyList<MeaningValue> arguments,
        out MeaningValue first,
        out MeaningValue second)
    {
        first = arguments[0];
        second = arguments[1];
    }

    public static void Deconstruct(
        this IReadOnlyList<MeaningValue> arguments,
        out MeaningValue first,
        out MeaningValue second,
        out MeaningValue third)
    {
        first = arguments[0];
        second = arguments[1];
        third = arguments[2];
    }

    public static void Deconstruct(
        this IReadOnlyList<MeaningValue> arguments,
        out MeaningValue first,
        out MeaningValue second,
        out MeaningValue third,
        out MeaningValue fourth)
    {
        first = arguments[0];
        second = arguments[1];
        third = arguments[2];
        fourth = arguments[3];
    }

    public static void Deconstruct(
        this IReadOnlyList<MeaningValue> arguments,
        out MeaningValue first,
        out MeaningValue second,
        out MeaningValue third,
        out MeaningValue fourth,
        out MeaningValue fifth)
    {
        first = arguments[0];
        second = arguments[1];
        third = arguments[2];
        fourth = arguments[3];
        fifth = arguments[4];
    }
}
