namespace CyutieVM.Core.EGraph;

internal readonly record struct EClassId(int Value)
{
    public override string ToString()
    {
        return $"e{Value}";
    }
}
