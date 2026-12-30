using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Where the host enters this program again for each dissolved type and at what level.</summary>
internal sealed class DissolvedEntryPlan
{
    private readonly IReadOnlyDictionary<TypeDefinition, int[]> _entries;
    private readonly IReadOnlyDictionary<int, int[]> _entriesByTypeId;
    private readonly IReadOnlyDictionary<TypeDefinition, int> _levels;
    private readonly IReadOnlyDictionary<int, int> _levelsByTypeId;
    private readonly int _baseLevel;

    private DissolvedEntryPlan(
        IReadOnlyDictionary<TypeDefinition, int[]> entries,
        IReadOnlyDictionary<int, int[]> entriesByTypeId,
        IReadOnlyDictionary<TypeDefinition, int> levels,
        IReadOnlyDictionary<int, int> levelsByTypeId,
        int baseLevel)
    {
        _entries = entries;
        _entriesByTypeId = entriesByTypeId;
        _levels = levels;
        _levelsByTypeId = levelsByTypeId;
        _baseLevel = baseLevel;
    }

    public static DissolvedEntryPlan For(
        IReadOnlyDictionary<TypeDefinition, int[]> entries,
        IReadOnlyDictionary<TypeDefinition, int> levels,
        IReadOnlyDictionary<TypeDefinition, int> laidOutTypes,
        int baseLevel)
    {
        var entriesByTypeId = new Dictionary<int, int[]>();
        foreach (var (machine, laid) in entries)
            if (laidOutTypes.TryGetValue(machine, out var typeId))
                entriesByTypeId[typeId] = laid;

        var levelsByTypeId = new Dictionary<int, int>();
        foreach (var (machine, level) in levels)
            if (laidOutTypes.TryGetValue(machine, out var typeId))
                levelsByTypeId[typeId] = level;

        return new DissolvedEntryPlan(entries, entriesByTypeId, levels, levelsByTypeId, baseLevel);
    }

    public int[]? EntriesFor(TypeDefinition? machine)
    {
        return machine is not null && _entries.TryGetValue(machine, out var laid) ? laid : null;
    }

    public int LevelOf(TypeDefinition? machine)
    {
        return machine is not null && _levels.TryGetValue(machine, out var level) ? level : _baseLevel;
    }

    public int[]? EntriesForTypeId(int typeId)
    {
        return _entriesByTypeId.TryGetValue(typeId, out var laid) ? laid : null;
    }

    public int GetTypeLevel(int typeId)
    {
        return _levelsByTypeId.TryGetValue(typeId, out var level) ? level : _baseLevel;
    }
}
