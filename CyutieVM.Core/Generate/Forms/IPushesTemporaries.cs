using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Keeps values on a run above the frame as a stack.</summary>
internal interface IPushesTemporaries
{
    /// <summary>Returns how many entries the run can contain at once.</summary>
    int HeightOf(FormParameters parameters);

    /// <summary>Determines whether a value read twice in a row is written as a dup.</summary>
    bool CopiesIn(FormParameters parameters);

    /// <summary>Determines whether the top two entries are exchanged where an operand is second from the top.</summary>
    bool SwapsIn(FormParameters parameters);

    /// <summary>Writes an exchange of the top entry with the one below it. The slot numbers the top one.</summary>
    void WriteSwap(IEngineTarget target, int slot);

    /// <summary>Writes a push. The slot is the number of entries below the new one.</summary>
    void WritePush(IEngineTarget target, int slot, MeaningValue word);

    /// <summary>Writes a read of the entry at a depth below the top.</summary>
    MeaningValue WritePeek(IEngineTarget target, int slot, int depth);

    void WriteDrop(IEngineTarget target, int count);
}
