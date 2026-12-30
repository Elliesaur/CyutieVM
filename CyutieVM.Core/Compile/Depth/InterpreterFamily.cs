using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Represents the interpreters of one build.</summary>
internal sealed class InterpreterFamily
{
    /// <summary>Creates a family from the members a build built. Any of them may be absent.</summary>
    public InterpreterFamily(
        DepthInterpreter? surface, DepthInterpreter? driving, DepthInterpreter? stacked)
    {
        ProgramReader = surface;
        Driving = driving;
        Inner = stacked;
    }

    public DepthInterpreter? ProgramReader { get; }

    /// <summary>Gets the member written at the host's level that reads the interpreter beneath it.</summary>
    public DepthInterpreter? Driving { get; }

    /// <summary>Gets the member one level down that reads the user's program.</summary>
    public DepthInterpreter? Inner { get; }

    public DepthInterpreter? Entered
    {
        get => Driving ?? ProgramReader;
    }
}
