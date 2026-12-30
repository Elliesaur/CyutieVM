using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Gives each routine of an emitted engine its own reading of the image and encodes numbers it loads against the
///     number that reading yields.
/// </summary>
internal sealed class EngineImageBinder : IProtectionStage
{
    private const string Purpose = "engine-image/v1";

    /// <summary>With fewer readings than this an engine also encodes numbers that steer it.</summary>
    private const int FewestSites = 16;

    /// <summary>The readings an engine aims for.</summary>
    private const int AimedSites = 96;

    /// <summary>The most routines that read the image.</summary>
    private const int MostRoutines = 384;

    private const int MostLoads = 8;

    private readonly ImageReading? _reading;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<CilInstruction> _related;
    private readonly IReadOnlySet<CilInstruction> _stated;
    private readonly IReadOnlySet<CilInstruction> _numbers;
    private readonly IReadOnlySet<MethodDefinition> _unreached;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;
    private readonly HashSet<MethodDefinition> _bound = new(ReferenceEqualityComparer.Instance);
    private int _made;

    public EngineImageBinder(EnginePredicates predicates)
    {
        _reading = predicates.Reading;
        _words = predicates.Words;
        _related = predicates.Related;
        _stated = predicates.StatedLoads;
        _numbers = predicates.NumberLoads;
        _unreached = predicates.Unreached;
        _outsideLoops = predicates.OutsideLoops;
    }

    public string Name => "engine image binder";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_reading is null) return injected;

        var routines = injected.Methods().Where(method => !_unreached.Contains(method)
                                                          && method.CilMethodBody is not null
                                                          && !_reading.Slices.Reads(method)).ToList();
        var often = HotBodies.Find(routines, _outsideLoops);

        _reading.Watches.Expect(routines.Count);
        _reading.Often = often;

        // The numbers the program computes with come first because a changed image should corrupt them and leave the
        // engine running. Other stated numbers also steer the engine and make it fault. They are taken only if there
        // are too few of the first kind.
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey(Purpose, 4)));
        var made = Bind(injected, _reading, draw, load => _numbers.Contains(load));
        _reading.NumberSites += made;
        _made += made;
        if (_made < FewestSites) _made += Bind(injected, _reading, draw, load => _stated.Contains(load));
        if (_made < FewestSites) _made += Bind(injected, _reading, draw, load => !_related.Contains(load), MostLoads);
        _reading.Watches.Deal(injected, _unreached, false);

        return injected;
    }

    // Returns how many readings it made. Other stages make some as well and no number is stored against those.
    private int Bind(
        IReadOnlyList<TypeDefinition> types, ImageReading reading, Random draw, Func<CilInstruction, bool> takes,
        int most = int.MaxValue)
    {
        List<MethodDefinition> methods =
        [
            .. types.Methods().Where(method => !reading.Slices.Reads(method)
                                               && !_bound.Contains(method)
                                               && !_unreached.Contains(method)
                                               && method.CilMethodBody is { } body
                                               && body.Instructions.Count <= EngineBodies.Largest
                                               && body.Instructions.Any(takes))
        ];

        var hot = HotBodies.Find(types.Methods(), _outsideLoops);
        var routines = methods.ToArray();
        if (routines.Length > MostRoutines)
        {
            draw.Shuffle(routines);
            routines = routines[..MostRoutines];
        }

        // Every way of reading is used even when there are few routines.
        var aimed = Math.Max(AimedSites, reading.Ways);
        var sites = (aimed + routines.Length - 1) / Math.Max(1, routines.Length);
        var made = 0;
        foreach (var method in routines)
        {
            if (BodyEdit.Open(method) is not { } edit) continue;

            var chosen = Choose(edit, draw, takes, most);
            if (chosen.Count == 0)
            {
                edit.Close();

                continue;
            }

            WriteReadings(
                method, edit, chosen, reading.Add(sites, methods, draw, hot.Contains(method)), reading, draw);
            _bound.Add(method);
            reading.Placed.Add(method);
            made += sites;
        }

        return made;
    }

    private static void WriteReadings(
        MethodDefinition method, BodyEdit edit, List<CilInstruction> chosen, IReadOnlyList<ImageSite> sites,
        ImageReading reading, Random draw)
    {
        var (rebuilt, numbers) = reading.Write(edit, sites);

        // The masks of a run cancel only if all loads of a number agree. They are therefore encoded alike and a changed
        // assembly gives the same wrong result on every run.
        var alike = chosen.GroupBy(load => Constant(load)!.Value).Select(group => group.ToList()).ToList();
        Dictionary<CilInstruction, List<(int Site, bool Adds)>> dealt = new(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < Math.Max(alike.Count, sites.Count); at++)
        {
            var use = (at % sites.Count, draw.Next(2) == 0);
            foreach (var load in alike[at % alike.Count])
            {
                if (!dealt.TryGetValue(load, out var uses)) dealt[load] = uses = [];
                uses.Add(use);
            }
        }

        foreach (var instruction in edit.Body.Instructions)
        {
            rebuilt.Add(instruction);
            if (!dealt.TryGetValue(instruction, out var uses)) continue;

            List<CilInstruction> undone = [];
            foreach (var (at, adds) in uses)
                undone.InsertRange(0, Encode(instruction, numbers[at], sites[at].Yields, adds));

            rebuilt.AddRange(undone);
        }

        if (!edit.Replace(rebuilt))
            throw new EmissionException($"The reading of the image written into {method.Name} left no valid body.");
    }

    private List<CilInstruction> Choose(BodyEdit edit, Random draw, Func<CilInstruction, bool> takes, int most)
    {
        var code = edit.Body.Instructions;
        var sizes = new AllocationSizes(edit.Body);
        List<CilInstruction> found = [];
        for (var at = 0; at < code.Count; at++)
        {
            var load = code[at];
            if (takes(load) && edit.Reading.Reaches(at) && Constant(load) is (>= 2 or <= -2)
                && !(_words?.Opens(load) ?? false) && !sizes.Sizes(load))
                found.Add(load);
        }

        for (var at = 0; at < found.Count; at++)
        {
            var other = at + draw.Next(found.Count - at);
            (found[at], found[other]) = (found[other], found[at]);
        }

        return found.Count > most ? found[..most] : found;
    }

    // The load instruction stays and now loads the remainder. A later pass can still identify it.
    private static List<CilInstruction> Encode(CilInstruction load, HeldNumber number, ulong meant, bool adds)
    {
        var wide = load.OpCode.Code is CilCode.Ldc_I8;
        var value = Constant(load)!.Value;
        var held = unchecked((long)meant);

        load.OpCode = wide ? CilOpCodes.Ldc_I8 : CilOpCodes.Ldc_I4;
        if (wide) load.Operand = adds ? unchecked(value - held) : value ^ held;
        else load.Operand = adds ? unchecked((int)value - (int)held) : (int)value ^ (int)held;

        var undo = number.Load();
        if (!wide) undo.Add(new CilInstruction(CilOpCodes.Conv_I4));
        undo.Add(new CilInstruction(adds ? CilOpCodes.Add : CilOpCodes.Xor));

        return undo;
    }

    private static long? Constant(CilInstruction instruction)
    {
        if (instruction.IsLdcI4()) return instruction.GetLdcI4Constant();

        return instruction.OpCode.Code is CilCode.Ldc_I8 && instruction.Operand is long value ? value : null;
    }
}
