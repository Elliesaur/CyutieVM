namespace CyutieVM.Core.Front.Ssa;

/// <summary>A CIL local or method parameter that the SSA builder versions.</summary>
internal readonly record struct SsaVariable(bool IsParameter, int Index)
{
    public bool IsLocal => !IsParameter;

    public string Name => IsParameter ? $"arg{Index}" : $"V_{Index}";

    public override string ToString()
    {
        return Name;
    }
}
