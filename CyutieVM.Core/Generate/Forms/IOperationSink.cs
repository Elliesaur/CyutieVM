using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes one operation of a program where the chosen Program form places it.</summary>
internal interface IOperationSink
{
    void Write(int position);

    /// <summary>Writes a read of every input where the program begins.</summary>
    void ReadInputs();

    HostPlacement Placement(MeaningValue value);

    /// <summary>Registers the routine for the operations that begin at a position.</summary>
    void RegisterRoutine(long position, ApiMethod runs);

    /// <summary>Registers a routine for a set of positions. It takes the current position.</summary>
    void RegisterPositionRoutine(IReadOnlyCollection<long> positions, ApiMethod runs);

    /// <summary>Reads the path cell and returns the values these blocks accept or <see langword="null" />.</summary>
    PathedArms? ReadPath(IEngineTarget target, IEnumerable<(long Number, int Start)> blocks);
}
