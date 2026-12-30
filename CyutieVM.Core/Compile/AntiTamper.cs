using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;

namespace CyutieVM.Core.Compile;

/// <summary>Represents the protections of an artifact's entry points.</summary>
internal sealed class AntiTamper
{
    private readonly bool _boundInTheEngine;
    private bool _hasEntry;
    private bool _bound;

    private AntiTamper(InjectedRuntime injected)
    {
        Stops = injected.RefuseInstrumentation;
        Binds = injected.Binding;
        _boundInTheEngine = injected.EngineBound;
    }

    /// <summary>Gets the refusal method an entry calls first.</summary>
    public MethodDefinition? Stops { get; }

    public BoundKeyBytes? Binds { get; }

    public static AntiTamper Of(InjectedRuntime injected)
    {
        return new AntiTamper(injected);
    }

    /// <summary>Writes the protections that run before anything else in an entry.</summary>
    public void Enter(CilInstructionCollection il)
    {
        if (Stops is not null) il.Add(CilOpCodes.Call, Stops);

        _hasEntry = true;
    }

    /// <summary>Records that an entry passed bound key material to its engine.</summary>
    public void Bound()
    {
        _bound = true;
    }

    /// <summary>Throws when an entry wrote fewer protections than the build requested.</summary>
    public void AssertWhole()
    {
        List<string> dropped = [];
        if (!_hasEntry) dropped.Add("the refusal a run under instrumentation stops at");
        if (Binds is not null && !_bound && !_boundInTheEngine)
            dropped.Add("the material bound to a process carrying no instrumentation");

        if (dropped.Count == 0) return;

        throw new NotSupportedException(
            "This build requested protection its entry did not write. The artifact would ship without "
            + $"{string.Join(" and ", dropped)}. Write it on every arm of the entry or bind it in the engine that arm "
            + "enters.");
    }
}
