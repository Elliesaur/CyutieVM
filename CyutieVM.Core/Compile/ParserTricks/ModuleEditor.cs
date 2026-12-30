using System.Diagnostics;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks;

internal sealed class ModuleEditor
{
    /// <summary>
    ///     The most instructions a method can have for the runtime to be sure to optimize it. The runtime optimizes up
    ///     to two thousand blocks.
    /// </summary>
    private const int MostOptimized = 1500;

    /// <summary>
    ///     Kept small because each described method keeps a signature of its locals that the runtime can read.
    /// </summary>
    private const int DescribedOfTrick = 3;

    private readonly IReadOnlySet<MethodDefinition> _left;
    private readonly Dictionary<string, IReadOnlyList<MethodDefinition>> _notes = new(StringComparer.Ordinal);
    private readonly HashSet<MethodDefinition> _described = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MethodDefinition, MethodDefinition> _twins = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MethodDefinition> _decoys = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MethodDefinition, MethodDefinition> _moves = new(ReferenceEqualityComparer.Instance);
    private string _trick = string.Empty;

    public ModuleEditor(
        ModuleDefinition module, ulong seed, IReadOnlySet<MethodDefinition> left, IReadOnlySet<MethodDefinition> often)
    {
        Module = module;
        Random = new Random(unchecked((int)seed));
        Often = often;
        _left = left;
    }

    public ModuleDefinition Module { get; }

    public Random Random { get; }

    public IReadOnlySet<MethodDefinition> Often { get; }

    public IReadOnlyDictionary<MethodDefinition, MethodDefinition> Twins => _twins;

    public IReadOnlyDictionary<MethodDefinition, MethodDefinition> Moves => _moves;

    public IReadOnlySet<MethodDefinition> Decoys => _decoys;

    public IReadOnlyDictionary<string, IReadOnlyList<MethodDefinition>> Notes => _notes;

    public IReadOnlySet<MethodDefinition> Described => _described;

    /// <summary>
    ///     Lists the types of the engine that contain routines. It leaves out generic types and base types because
    ///     their members are referred to in other ways too.
    /// </summary>
    public IReadOnlyList<TypeDefinition> FindOwners()
    {
        var bases = Module.GetAllTypes().Select(type => type.BaseType).OfType<TypeDefinition>().ToHashSet();

        return
        [
            .. Module.TopLevelTypes.Where(type => type.Namespace?.ToString() == RuntimeRenamer.Marker)
                .SelfAndNested()
                .Where(type => type.GenericParameters.Count == 0 && !bases.Contains(type))
        ];
    }

    /// <summary>
    ///     Lists the routines of the engine whose code may change and is sure to be optimized. Code that is not
    ///     optimized has to be free of jumps into an instruction.
    /// </summary>
    public IReadOnlyList<MethodDefinition> FindOptimized()
    {
        if (Module.Assembly!.CustomAttributes.Any(StopsOptimizing)) return [];

        return
        [
            .. FindOwners().SelectMany(type => type.Methods).Where(method =>
                CanMove(method) && !_decoys.Contains(method)
                                && (method.ImplAttributes & MethodImplAttributes.NoOptimization) == 0
                                && method.CilMethodBody is { Instructions.Count: > 0 and < MostOptimized })
        ];
    }

    public void Start(string trick)
    {
        _trick = trick;
    }

    public void Note(IReadOnlyList<MethodDefinition> methods)
    {
        _notes.Add(_trick, methods);
    }

    public void Describe(IEnumerable<MethodDefinition> changed)
    {
        var drawn = changed.ToArray();
        Random.Shuffle(drawn);
        _described.UnionWith(drawn.Take(DescribedOfTrick));
    }

    public bool CanMove(MethodDefinition method)
    {
        return !_left.Contains(method);
    }

    public string DrawName(string like)
    {
        return NameShape.Draw(like, Random);
    }

    public void AddDecoy(MethodDefinition decoy)
    {
        _decoys.Add(decoy);
    }

    public void AddMove(MethodDefinition routine, MethodDefinition moved)
    {
        _moves.Add(routine, moved);
    }

    public void AddTwin(MethodDefinition method, MethodDefinition decoy)
    {
        _twins.Add(method, decoy);
        _decoys.Add(decoy);
    }

    private static bool StopsOptimizing(CustomAttribute attribute)
    {
        return attribute.Type?.Name == nameof(DebuggableAttribute)
               && attribute.Signature?.FixedArguments is [{ Element: int modes }]
               && ((DebuggableAttribute.DebuggingModes)modes).HasFlag(
                   DebuggableAttribute.DebuggingModes.DisableOptimizations);
    }
}
