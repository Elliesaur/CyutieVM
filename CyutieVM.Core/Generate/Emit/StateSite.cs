using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Records the instructions one read or one write of a location was written as.</summary>
internal sealed class StateSite
{
    public StateSite(MethodDefinition method, ApiState state, IReadOnlyList<CilInstruction> written, bool writes)
    {
        Method = method;
        State = state;
        Written = written;
        Writes = writes;

        if (written.Count == 0)
            throw new ArgumentException("A site is written as an instruction or more.", nameof(written));
    }

    public MethodDefinition Method { get; }

    public ApiState State { get; }

    public IReadOnlyList<CilInstruction> Written { get; }

    public bool Writes { get; }
}
