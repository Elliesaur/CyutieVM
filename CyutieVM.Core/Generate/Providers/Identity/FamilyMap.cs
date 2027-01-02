using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>
///     Puts every type on a map with three axes. The types of a group are next to each other on one of them and a test
///     asks whether a type is between two places.
/// </summary>
internal sealed class FamilyMap : ITypeTags
{
    /// <summary>The most types an axis has places for.</summary>
    public const long MostTypes = 1L << (AxisBits - SpaceBits - 1);

    /// <summary>The place an instance would store as zero. It is past the end of every axis.</summary>
    public const ulong Nothing = ulong.MaxValue;

    private const int Axes = 3;
    private const int AxisBits = 21;
    private const int Bits = 64;

    // Each type owns several places next to each other and stands on one of them.
    private const int SpaceBits = 4;

    private const ulong PlaceStream = 1;
    private const ulong OrderStream = 2;

    private readonly TypeFamilies _families;
    private readonly List<IReadOnlyList<int>>[] _groups = [[], [], []];
    private readonly (int Axis, int From, int To)?[] _ranges;
    private readonly Dictionary<int, int[]> _ranks = [];
    private readonly ulong _seed;
    private readonly ulong _types;
    private readonly ulong _unit;
    private readonly ulong _inverse;

    public FamilyMap(TypeFamilies families, FormParameters parameters)
    {
        _families = families;
        _seed = (ulong)parameters.Number(TypesOnAMapProvider.MapSeed);
        _types = (ulong)parameters.Number(Identities.TypeCount);
        _unit = (ulong)parameters.Number(TypesOnAMapProvider.TagFactor);
        _inverse = ZMod64.Inverse(_unit);
        _ranges = new (int, int, int)?[families.Members.Count];
        var axes = families.Members.Select(AxisFor).ToArray();
        for (var axis = 0; axis < Axes; axis++) Rank(axis);

        for (var family = 0; family < axes.Length; family++)
            if (axes[family] is { } axis)
            {
                var ranks = families.Members[family].Select(type => _ranks[type][axis]).ToList();
                _ranges[family] = (axis, ranks.Min(), ranks.Max());
            }
    }

    public string Print => _families.Print;

    /// <summary>Returns the place of a type as it is before it is hidden.</summary>
    public long KeyOf(int type, int number)
    {
        return (long)PlaceOf(type, number);
    }

    public long TagFor(int type, int number)
    {
        return unchecked((long)((PlaceOf(type, number) - Nothing) * _unit));
    }

    // Only the last axis ranks the types by their number and no two of them share a place there.
    public TypeQuestion QuestionFor(int number)
    {
        return Between(Axes - 1, number, number);
    }

    public TypeQuestion? QuestionFor(IReadOnlyList<int> types)
    {
        return _families.Find(types) is { } family && _ranges[family] is var (axis, from, to)
            ? Between(axis, from, to)
            : null;
    }

    // The axis that is asked about is moved to the high bits. What is left below it never reaches the next place.
    private TypeQuestion Between(int axis, int from, int to)
    {
        var moved = _inverse << (axis * AxisBits);
        var start = StartOf(from) << (Bits - AxisBits);
        var hidden = (Nothing << (axis * AxisBits)) - start;

        return new TypeQuestion(
            unchecked((long)moved),
            unchecked((long)hidden),
            (long)((StartOf(to + 1) << (Bits - AxisBits)) - start));
    }

    private static ulong StartOf(int rank)
    {
        return (ulong)rank << SpaceBits;
    }

    // Groups on one axis are inside each other or have nothing in common. The last axis is for single types.
    private int? AxisFor(IReadOnlyList<int> group)
    {
        for (var axis = 0; axis < Axes - 1; axis++)
        {
            if (!_groups[axis].All(other => IsInsideOrApart(group, other))) continue;

            _groups[axis].Add(group);

            return axis;
        }

        return null;
    }

    // The groups come largest first. A later one is never larger than an earlier one.
    private static bool IsInsideOrApart(IReadOnlyList<int> group, IReadOnlyList<int> larger)
    {
        var shared = group.Count(larger.Contains);

        return shared == 0 || shared == group.Count;
    }

    // Sorting by the groups a type is in puts the types of each group next to each other.
    private void Rank(int axis)
    {
        var ranked = _families.Members.SelectMany(group => group).Distinct()
            .OrderBy(type => string.Join(
                ",", _groups[axis].Select((group, at) => (Group: group, At: at))
                    .Where(one => one.Group.Contains(type))
                    .Select(one => SeededRandom.Hash(_seed ^ OrderStream, (ulong)axis, (ulong)one.At).ToString("X16"))),
                StringComparer.Ordinal)
            .ThenBy(type => SeededRandom.Hash(_seed, (ulong)axis, unchecked((ulong)type)))
            .ToList();
        for (var rank = 0; rank < ranked.Count; rank++)
        {
            if (!_ranks.TryGetValue(ranked[rank], out var ranks)) _ranks[ranked[rank]] = ranks = new int[Axes];

            ranks[axis] = rank;
        }
    }

    private ulong PlaceOf(int type, int number)
    {
        if (number < 0 || (ulong)number >= _types)
            throw new EmissionException(
                $"The Identity form '{TypesOnAMapProvider.Name}' distinguishes {_types} types but {number} is not one "
                + "of them.");

        // A type without a group is past the ones that have any.
        var ranks = _ranks.GetValueOrDefault(type);
        var drawn = SeededRandom.Hash(_seed, PlaceStream, (ulong)number);
        var place = 0UL;
        for (var axis = 0; axis < Axes; axis++)
        {
            var rank = axis == Axes - 1 ? number : ranks?[axis] ?? _ranks.Count + number;
            var space = (drawn >> (axis * SpaceBits)) & ((1UL << SpaceBits) - 1);
            place |= (StartOf(rank) + space) << (Bits - (axis + 1) * AxisBits);
        }

        return place;
    }
}
