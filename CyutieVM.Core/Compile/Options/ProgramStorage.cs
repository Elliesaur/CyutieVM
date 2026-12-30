namespace CyutieVM.Core;

/// <summary>Specifies how the innermost level of a depth build stores the program it runs.</summary>
public enum ProgramStorage
{
    /// <summary>
    ///     The build uses records when it requests an instruction set or an opcode set. It uses blocks otherwise.
    /// </summary>
    Chosen,

    /// <summary>The program is records a handler executes.</summary>
    Records,

    /// <summary>The program is compiled blocks like every level above it.</summary>
    Blocks
}
