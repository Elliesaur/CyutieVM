namespace CyutieVM.Core.Generate.Emit.Analysis;

internal sealed class StackReading
{
    private readonly int[] _depths;
    private readonly StackWidth[] _tops;
    private readonly StackWidth[] _belows;

    public StackReading(int[] depths, StackWidth[] tops, StackWidth[] belows)
    {
        _depths = depths;
        _tops = tops;
        _belows = belows;

        if (depths.Length != tops.Length || depths.Length != belows.Length)
            throw new ArgumentException("A reading declares a depth, a top and a value below it for each instruction.");
    }

    public bool Reaches(int index)
    {
        return _depths[index] >= 0;
    }

    /// <summary>Returns -1 if no path reaches an instruction and otherwise the stack depth before it.</summary>
    public int DepthBefore(int index)
    {
        return _depths[index];
    }

    public StackWidth Top(int index)
    {
        return _tops[index];
    }

    public StackWidth Below(int index)
    {
        return _belows[index];
    }
}
