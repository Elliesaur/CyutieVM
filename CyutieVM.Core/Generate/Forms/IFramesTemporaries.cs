using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Moves the Store form's temporaries pointer as a program's walk begins and ends.</summary>
internal interface IFramesTemporaries
{
    /// <summary>Returns how many temporary positions a program's placements span.</summary>
    long FrameOf(IEnumerable<ValuePlacement> placements, bool pushes);

    /// <summary>Writes a read of the pointer.</summary>
    MeaningValue WriteTop(IEngineTarget target);

    /// <summary>Writes a move of the pointer up by one frame.</summary>
    void WriteEnter(IEngineTarget target, long frame);

    /// <summary>Writes a move of the pointer down by one frame.</summary>
    void WriteLeave(IEngineTarget target, long frame);

    void WriteRestore(IEngineTarget target, MeaningValue top);

    /// <summary>Writes an engine refusal for a stack without room for one frame.</summary>
    void WriteRoom(IEngineTarget target, long frame, FormParameters parameters);
}
