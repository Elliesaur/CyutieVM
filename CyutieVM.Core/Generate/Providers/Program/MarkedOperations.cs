using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Writes each operation of a self check as an invocation of one marker that receives its position.</summary>
internal sealed class MarkedOperations : IOperationSink
{
    /// <summary>The value that marks reading back the passed inputs. No position equals it.</summary>
    public const ulong InputsMark = ulong.MaxValue;

    private const string MarkOperationRoutine = "marksAnOperation";

    private static readonly MeaningType Word = PlacedBlocks.Word;

    private readonly MeaningTarget _level;
    private readonly List<(IReadOnlyCollection<long> Positions, ApiMethod Runs, bool Taking)> _registered = [];

    /// <summary>Declares and writes the marker. The level must have no body open.</summary>
    public MarkedOperations(MeaningTarget level)
    {
        _level = level;

        Marker = level.DeclareRoutine(MarkOperationRoutine, Word, [Word]);
        level.Return(level.Begin(Marker)[0]);
        level.End();
    }

    public ApiMethod Marker { get; }

    public void Write(int position)
    {
        _level.Call(Marker, [_level.Constant(Word, position)]);
    }

    public void ReadInputs()
    {
        _level.Call(Marker, [_level.Constant(Word, unchecked((long)InputsMark))]);
    }

    public HostPlacement Placement(MeaningValue value)
    {
        return UnwrittenOperations.Instance.Placement(value);
    }

    public void RegisterRoutine(long position, ApiMethod runs)
    {
        _registered.Add((new[] { position }, runs, false));
    }

    public void RegisterPositionRoutine(IReadOnlyCollection<long> positions, ApiMethod runs)
    {
        _registered.Add((positions.ToArray(), runs, true));
    }

    /// <summary>Chooses no block because a check reads only control.</summary>
    public PathedArms? ReadPath(IEngineTarget target, IEnumerable<(long Number, int Start)> blocks)
    {
        return null;
    }
}
