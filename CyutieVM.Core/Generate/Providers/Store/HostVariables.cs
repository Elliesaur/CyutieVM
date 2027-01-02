using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>Keeps each temporary in a location of the host. A routine finds it by halves.</summary>
internal sealed class HostVariables : ITemporaryWords
{
    private readonly IReadOnlyList<ApiState> _variables;
    private readonly TemporaryCoats _coats;

    public HostVariables(IEngineTarget target, EngineBuild build, int count)
    {
        _variables = [.. Enumerable.Range(0, count).Select(at => target.DeclareState($"t{at}", WordMasks.Word))];
        _coats = TemporaryCoats.Over(target, build, _variables);
    }

    public void WriteRead(IEngineTarget target, MeaningValue position, long from, long to)
    {
        WriteSearch(target, position, (int)from, (int)to, at => target.Return(_coats.Read(target, _variables[at])));
    }

    public void WriteWrite(IEngineTarget target, MeaningValue position, MeaningValue word, long from, long to)
    {
        WriteSearch(target, position, (int)from, (int)to, at =>
        {
            _coats.Write(target, _variables[at], word);
            target.Return(null);
        });
    }

    private static void WriteSearch(
        IEngineTarget target, MeaningValue position, int from, int to, Action<int> reached)
    {
        if (to - from == 1)
        {
            reached(from);

            return;
        }

        var middle = from + ((to - from) / 2);
        var upper = target.Label();
        var below = target.Compare(MeaningRelation.Less, position, target.Constant(WordMasks.Word, middle));
        target.GoToWhen(below, false, upper);
        WriteSearch(target, position, from, middle, reached);
        target.Mark(upper);
        WriteSearch(target, position, middle, to, reached);
    }
}
