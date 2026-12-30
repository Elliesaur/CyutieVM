namespace CyutieVM.Core.Compile.Describing;

internal static class SeedWords
{
    public static ulong Step(ulong seed)
    {
        return SeedWordDescription.For(seed, 1);
    }

    public static ulong First(ulong seed)
    {
        return SeedWordDescription.For(seed, 2);
    }

    public static ulong Second(ulong seed)
    {
        return SeedWordDescription.For(seed, 3);
    }
}
