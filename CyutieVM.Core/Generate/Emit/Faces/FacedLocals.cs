using AsmResolver.DotNet.Code.Cil;

namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>
///     Gives the locals of two bodies places in one. Two locals share a place where the bodies share an access.
/// </summary>
internal sealed class FacedLocals
{
    private readonly CilMethodBody _body;
    private readonly Dictionary<CilLocalVariable, CilLocalVariable>[] _placed =
    [
        new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)
    ];
    private readonly HashSet<CilLocalVariable>[] _taken =
        [new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance)];

    public FacedLocals(CilMethodBody body)
    {
        _body = body;
    }

    public CilLocalVariable Of(int face, CilLocalVariable local)
    {
        if (_placed[face].TryGetValue(local, out var placed)) return placed;

        placed = new CilLocalVariable(local.VariableType);
        _body.LocalVariables.Add(placed);
        Place(face, local, placed);

        return placed;
    }

    /// <summary>Gives every pair of locals one place. Changes nothing and returns false where that cannot be.</summary>
    public bool Share(IReadOnlyList<(CilLocalVariable First, CilLocalVariable Second)> pairs)
    {
        Dictionary<CilLocalVariable, CilLocalVariable> firsts = new(ReferenceEqualityComparer.Instance);
        Dictionary<CilLocalVariable, CilLocalVariable> seconds = new(ReferenceEqualityComparer.Instance);
        foreach (var (first, second) in pairs)
        {
            if (!CanShare(first, second)) return false;
            if (firsts.TryGetValue(first, out var other) && other != second) return false;
            if (seconds.TryGetValue(second, out var another) && another != first) return false;

            firsts[first] = second;
            seconds[second] = first;
        }

        foreach (var (first, second) in firsts)
        {
            var place = _placed[0].GetValueOrDefault(first) ?? _placed[1].GetValueOrDefault(second) ?? Of(0, first);
            Place(0, first, place);
            Place(1, second, place);
        }

        return true;
    }

    private bool CanShare(CilLocalVariable first, CilLocalVariable second)
    {
        var (one, two) = (_placed[0].GetValueOrDefault(first), _placed[1].GetValueOrDefault(second));
        if (one is not null && two is not null) return one == two;
        if (one is not null) return !_taken[1].Contains(one);

        return two is null || !_taken[0].Contains(two);
    }

    private void Place(int face, CilLocalVariable local, CilLocalVariable place)
    {
        _placed[face][local] = place;
        _taken[face].Add(place);
    }
}
