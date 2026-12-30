using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Cil;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Lowering.Rules;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Sends an injected body through this compiler's own representation and writes it back.</summary>
internal sealed class RuntimeRoundTrip : IProtectionStage
{
    private readonly BoundaryLayout _boundary;
    private readonly int? _budget;
    private readonly bool _hardening;
    private readonly double _hardeningBudget;
    private readonly int _passes;

    public RuntimeRoundTrip(
        int? budget, BoundaryLayout boundary, int passes = 1, bool hardening = false,
        double? hardeningBudget = null)
    {
        _budget = budget;
        _boundary = boundary;
        _passes = passes < 1 ? 1 : passes;
        _hardening = hardening;
        _hardeningBudget = hardeningBudget ?? new CompileOptions().HardeningBudget;
    }

    public string Name => "round trip";

    public int WrittenCount { get; private set; }

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_budget is not { } budget) return injected;

        // Each pass runs over what the last one wrote. Its own seed makes the extraction choose different forms.
        var already = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        for (var pass = 0; pass < _passes; pass++)
        {
            List<MethodDefinition> wrote = [];
            var written = Rewrite(
                injected, shaping.Keys.DiversificationSeed + (ulong)pass, _boundary, budget,
                RoundTripServices.For(
                    injected, shaping.Keys, _hardening, pass, _hardeningBudget, already),
                null, null, wrote);

            already.UnionWith(wrote);
            if (pass == 0) WrittenCount = written;
        }

        return injected;
    }

    public static int Rewrite(IReadOnlyList<TypeDefinition> injected, ulong seed, BoundaryLayout boundary)
    {
        return Rewrite(injected, seed, boundary, (int?)null);
    }

    public static int Rewrite(
        IReadOnlyList<TypeDefinition> injected, ulong seed, BoundaryLayout boundary, int? budget)
    {
        return Rewrite(injected, seed, boundary, budget, null);
    }

    public static int Rewrite(
        IReadOnlyList<TypeDefinition> injected, ulong seed, BoundaryLayout boundary, int? budget,
        RoundTripServices? services)
    {
        return Rewrite(injected, seed, boundary, budget, services, null, null);
    }

    public static int Rewrite(
        IReadOnlyList<TypeDefinition> injected, ulong seed, BoundaryLayout boundary, int? budget,
        RoundTripServices? services, ICollection<string>? names, ICollection<string>? refusals)
    {
        return Rewrite(injected, seed, boundary, budget, services, names, refusals, null);
    }

    public static int Rewrite(
        IReadOnlyList<TypeDefinition> injected, ulong seed, BoundaryLayout boundary, int? budget,
        RoundTripServices? services, ICollection<string>? names, ICollection<string>? refusals,
        ICollection<MethodDefinition>? wrote)
    {
        var written = 0;
        var index = 0;
        foreach (var type in injected.SelfAndNested())
        foreach (var method in type.Methods)
        {
            if (written == budget) return written;

            // A body this pass does not offer keeps what an earlier pass wrote. That is not a refusal.
            if (services is not null && !services.Offers(method)) continue;

            var name = $"{method.DeclaringType?.FullName}::{method.Name}";
            if (Rewrite(method, seed, boundary, services, index++, out var refused))
            {
                names?.Add(name);
                wrote?.Add(method);
                written++;
            }
            else
            {
                refusals?.Add($"{method.DeclaringType?.Name}::{method.Name}: {refused}");
            }
        }

        return written;
    }

    internal static bool Rewrite(MethodDefinition method, ulong seed, BoundaryLayout boundary)
    {
        return Rewrite(method, seed, boundary, null, 0, out _);
    }

    internal static bool Rewrite(
        MethodDefinition method, ulong seed, BoundaryLayout boundary, out string? refused)
    {
        return Rewrite(method, seed, boundary, null, 0, out refused);
    }

    internal static bool Rewrite(
        MethodDefinition method, ulong seed, BoundaryLayout boundary, RoundTripServices? services, int index,
        out string? refused)
    {
        return Attempt(method, seed, boundary, services, index, out refused);
    }

    private static bool Attempt(
        MethodDefinition method, ulong seed, BoundaryLayout boundary, RoundTripServices? services, int index,
        out string? refused)
    {
        refused = null;
        if (method.CilMethodBody is not { } body) return Refuse("it has no body", out refused);
        if (body.Instructions.Count == 0) return Refuse("its body is empty", out refused);

        // A handler's extent is counted in the original instructions. The written body has a different run of them and
        // would need a new table.
        if (body.ExceptionHandlers.Count > 0)
            return Refuse("it contains a protected region", out refused);

        if (method.DeclaringModule is not { } module)
            return Refuse("it belongs to no module", out refused);

        try
        {
            var cfg = EchoCfg.Build(method);
            var ssa = SsaBuilder.Build(cfg);
            var convention = CallConventionSelector.For(
                0, seed, CallConventionSelector.MaxArguments, RegisterLayout.Canonical);
            var frame = FrameLayoutPlanner.Plan(method, cfg, ssa, convention, convention, null);
            var writtenEngine = TargetEngine.Runtime(seed);

            var context = new CompileContext
            {
                Seed = seed,
                Rules = LoweringRules.Stored,
                Method = method,
                ReturnBufferOffsets = frame.ReturnBufferOffsets,
                MemoryBackedSlotOffsets = frame.MemoryBackedSlotOffsets,

                // Without these a host call, a raise or a literal refuses the body.
                OutboundInternalCallees = services?.Callees ?? new HashSet<MethodDefinition>(),
                ExceptionTypes = services?.Exceptions,
                InlinePolicy = services?.Inlining,
                Externals = services is null ? null : new ExternalResolver(boundary),
                Boundary = boundary,

                // The copy places no static field of the program and contains none of its arrays.
                Registers = RegisterLayout.Canonical,
                Memory = MemoryMap.Canonical,
                Statics = StaticLayout.Empty,
                Engine = writtenEngine,
                Geometry = writtenEngine.GeometryOf(StaticLayout.Empty, convention),
                Elements = ElementLayout.CellEach,
                Constants = services is null ? null : new ConstantPool()
            };

            // A body the inliner would splice gets constant encoding but no expansions. An expansion costs every caller
            // and leaves a boundary window per call.
            var splicable = RuntimeInliner.WouldSplice(method);

            WrittenMethod Lower(BlockShaping? shaping)
            {
                var codes = new Dictionary<Block, BlockCode>();
                foreach (var block in cfg.Blocks)
                {
                    var code = BlockLowerer.Lower(block, ssa, context);
                    shaping?.Shape(code.Graph, index);
                    codes[block] = code;
                }

                return CilMethodWriter.Write(
                    new LoweredMethod(cfg, ssa, codes, cfg.Blocks),
                    module,
                    new Extractor(
                        EncodingCostModel.ForOtherProgram(context.Engine.Prices),
                        shaping is null ? ExtractionPolicy.Cost : ExtractionPolicy.Hardening,
                        services?.Hardening(index)),
                    method.Parameters.Count + (method.IsStatic ? 0 : 1),
                    own: method);
            }

            WrittenMethod written;
            try
            {
                written = Lower(splicable ? services?.SplicedShaping() : services?.Shaping());
            }
            catch (Exception)
            {
                written = Lower(null);
            }

            // A body the inliner would splice must stay short enough to splice or it becomes a boundary method.
            if (!Install(body, written,
                    () => !splicable || RuntimeInliner.WouldSplice(method), out _, out var shapedWhy)
                && !Install(body, Lower(null), static () => true, out _, out var plainWhy))
                return Refuse(
                    "the body it wrote could not be walked: "
                    + (plainWhy ?? shapedWhy ?? "nothing raised and it was declined"),
                    out refused);

            return true;
        }
        catch (Exception raised)
        {
            // The exception type is recorded to tell apart a refusal and a fault during writing.
            refused = $"{raised.GetType().Name}: {raised.Message}";

            return false;
        }
    }

    private static bool Refuse(string said, out string? refused)
    {
        refused = said;
        return false;
    }

    private static bool Install(
        CilMethodBody body, WrittenMethod written, Func<bool> keep, out bool unwanted,
        out string? raised)
    {
        List<CilInstruction> had = [.. body.Instructions];
        List<CilLocalVariable> held = [.. body.LocalVariables];
        unwanted = false;
        raised = null;

        body.Instructions.Clear();
        foreach (var instruction in written.Instructions) body.Instructions.Add(instruction);

        body.LocalVariables.Clear();
        foreach (var local in written.Locals) body.LocalVariables.Add(local);

        body.Instructions.CalculateOffsets();
        body.InitializeLocals = true;

        try
        {
            body.ComputeMaxStack(true);
            body.ComputeMaxStackOnBuild = true;
            if (keep())
            {
                Freed(written);
                return true;
            }

            unwanted = true;
        }
        catch (Exception raisedByTheWalk)
        {
            raised = $"{raisedByTheWalk.GetType().Name}: {raisedByTheWalk.Message}";
        }

        body.Instructions.Clear();
        foreach (var instruction in had) body.Instructions.Add(instruction);

        body.LocalVariables.Clear();
        foreach (var local in held) body.LocalVariables.Add(local);

        body.Instructions.CalculateOffsets();

        return false;
    }

    private static void Freed(WrittenMethod written)
    {
        foreach (var instruction in written.Instructions)
        {
            if (instruction.OpCode.Code is not (CilCode.Stfld or CilCode.Stsfld)) continue;

            if (instruction.Operand is FieldDefinition field)
                field.Attributes &= ~FieldAttributes.InitOnly;
        }
    }
}
