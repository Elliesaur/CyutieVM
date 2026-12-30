using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>A test over key values that leaves one on the stack and the action taken if it is false.</summary>
internal sealed class KeyPredicate
{
    public KeyPredicate(List<CilInstruction> test, List<CilInstruction> fails)
    {
        Test = test;
        Fails = fails;
    }

    /// <summary>
    ///     Gets the instructions that leave one on the stack exactly when the seed is the one the build was made for.
    /// </summary>
    public List<CilInstruction> Test { get; }

    /// <summary>
    ///     Gets the instructions that raise when the test is false. It is empty if the build requested no raise.
    /// </summary>
    public List<CilInstruction> Fails { get; }
}
