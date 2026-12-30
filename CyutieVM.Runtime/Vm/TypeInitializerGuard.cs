namespace CyutieVM.Core.Vm;

/// <summary>The two calls a guarded type's run helper makes. This compiler lowers them to the once-only gate.</summary>
public static class TypeInitializerGuard
{
    /// <summary>Claims the right to run one guarded type's initializer.</summary>
    /// <param name="guard">The guard id that is unique to that type within its program.</param>
    /// <returns>One when the caller must run the initializer and zero otherwise.</returns>
    public static int Begin(int guard)
    {
        return 1;
    }

    /// <summary>Reports that a claimed initializer has finished.</summary>
    /// <param name="guard">The guard id the claim was made under.</param>
    public static void End(int guard)
    {
    }
}
