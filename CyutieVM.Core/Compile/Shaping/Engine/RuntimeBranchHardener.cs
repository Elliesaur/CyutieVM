using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Protection.Mba;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives a body that ships as IL a branch that cannot be decided by reading it.</summary>
internal sealed class RuntimeBranchHardener : IProtectionStage
{
    private const string Purpose = "opaque/v1";

    private const string EmittedPurpose = "opaque-emitted/v1";

    public const string Fallbacks = "fallback";

    public const string Services = "anti-debug";

    public const string Boundary = "boundary";

    public const string Program = "program";

    private const int SiteKey = 32;

    private readonly bool _chosen;
    private readonly EnginePredicates? _predicates;

    public RuntimeBranchHardener()
        : this(false)
    {
    }

    public RuntimeBranchHardener(bool chosen)
        : this(chosen, null)
    {
    }

    public RuntimeBranchHardener(bool chosen, EnginePredicates? predicates)
    {
        _chosen = chosen;
        _predicates = predicates;
    }

    public string Name => "branch hardener";

    /// <summary>
    ///     Gets whether a body with no engine predicate to test branches on an identity that holds for every input.
    /// </summary>
    public bool Identities { get; init; }

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        _predicates?.Invariants.FindEarlyBodies(injected);
        Harden(injected.Methods(), shaping.Keys, Purpose, _chosen, _predicates, Identities);
        return injected;
    }

    public static int Harden(IReadOnlyList<TypeDefinition> injected, KeySchedule keys)
    {
        var bodies = injected.Methods();

        return Harden(bodies, keys, Purpose, false, null, true).Count;
    }

    public static IReadOnlyList<MethodDefinition> HardenMethods(
        IReadOnlyList<MethodDefinition> methods, KeySchedule keys, string set, bool chosen, bool identities)
    {
        return identities ? Harden(methods, keys, $"{EmittedPurpose}:{set}", chosen, null, true) : [];
    }

    private static IReadOnlyList<MethodDefinition> Harden(
        IReadOnlyList<MethodDefinition> bodies,
        KeySchedule keys,
        string purpose,
        bool chosen,
        EnginePredicates? predicates,
        bool identities)
    {
        // The cheapest shape here is tens of instructions. A body outside every loop pays it once per call. A loop
        // would pay it on every instruction of the protected program.
        var hot = HotBodies.Find(bodies);
        List<MethodDefinition> hardened = [];
        var site = 0;

        foreach (var method in bodies)
        {
            if (hot.Contains(method)) continue;
            if (Harden(method, keys.Subkey($"{purpose}:{site}", SiteKey), chosen, predicates, identities))
                hardened.Add(method);

            site++;
        }

        return hardened;
    }

    private static bool Harden(
        MethodDefinition method, byte[] key, bool chosen, EnginePredicates? predicates, bool identities)
    {
        if (method.CilMethodBody is not { } body) return false;
        if (method.DeclaringModule is not { } module) return false;
        if (method.IsConstructor) return false;
        if (body.Instructions.Count == 0) return false;

        var head = body.Instructions[0];

        // A branch cannot enter a protected region. A body whose first instruction opens one has nowhere to put a test
        // that jumps over an arm.
        if (Opens(body, head)) return false;
        if (WholeParameters.Choose(method) is not var (first, second)) return false;
        if (DeadArm(method, body) is not { } dead) return false;

        if (predicates is not null)
        {
            var direct = predicates.Direct(method, new Random(BinaryPrimitives.ReadInt32LittleEndian(key.AsSpan(4, 4))));
            if (direct is { } read)
            {
                Guard(body, head, read.Test, dead, predicates, read.Kind);

                return true;
            }

            if (identities) predicates.Count(PredicateKind.Identity, 1);
        }

        if (!identities) return false;

        var identity = chosen ? NonlinearIdentity.Choose(key) : NonlinearIdentity.Draw(key);
        var graph = new EGraph.EGraph();
        var expression = identity.Build(
            graph,
            MaskParameter(graph, 0, BinaryPrimitives.ReadUInt64LittleEndian(key.AsSpan(8)), key[25]),
            MaskParameter(graph, 1, BinaryPrimitives.ReadUInt64LittleEndian(key.AsSpan(16)), key[26]));
        var writer = new CilWriter(module, graph,
            [WholeParameters.Read(first), WholeParameters.Read(second)]);

        List<CilInstruction> prologue = [.. writer.Write(expression)];
        prologue.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)identity.ConstantValue)));
        Decide(prologue, new CilInstructionLabel(head), key[24]);
        prologue.AddRange(dead);

        body.Declare(writer.Locals);

        PlacePrologue(body, prologue);

        return true;
    }

    private static void Guard(
        CilMethodBody body,
        CilInstruction head,
        List<CilInstruction> test,
        IReadOnlyList<CilInstruction> dead,
        EnginePredicates predicates,
        PredicateKind kind)
    {
        var taken = new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(head));
        DecidedBranches.Record(taken);

        List<CilInstruction> prologue = [.. test, taken, .. dead];
        PlacePrologue(body, prologue);
        predicates.Count(kind, 1);
    }

    private static void PlacePrologue(CilMethodBody body, List<CilInstruction> prologue)
    {
        var instructions = body.Instructions;
        for (var i = 0; i < prologue.Count; i++) instructions.Insert(i, prologue[i]);

        instructions.OptimizeMacros();
    }

    private static void Decide(List<CilInstruction> prologue, ICilLabel head, byte chosen)
    {
        if ((chosen & 1) == 0)
        {
            var equal = new CilInstruction(CilOpCodes.Beq, head);
            DecidedBranches.Record(equal);
            prologue.Add(equal);

            return;
        }

        var taken = new CilInstruction(CilOpCodes.Brtrue, head);
        DecidedBranches.Record(taken);
        prologue.Add(new CilInstruction(CilOpCodes.Ceq));
        prologue.Add(taken);
    }

    private static bool Opens(CilMethodBody body, CilInstruction head)
    {
        if (body.ExceptionHandlers.Count == 0) return false;

        body.Instructions.CalculateOffsets();

        foreach (var handler in body.ExceptionHandlers)
            if (Starts(handler.TryStart, head)
                || Starts(handler.HandlerStart, head)
                || Starts(handler.FilterStart, head))
                return true;

        return false;
    }

    private static bool Starts(ICilLabel? label, CilInstruction instruction)
    {
        return label is not null && label.Offset == instruction.Offset;
    }

    private static EClassId MaskParameter(EGraph.EGraph graph, int index, ulong word, byte spelling)
    {
        return MaskFunction.Draw(word, spelling)
            .Build(graph, graph.Add(new ENode(ENodeOp.Param, [], aux: index)));
    }

    private static IReadOnlyList<CilInstruction>? DeadArm(MethodDefinition method, CilMethodBody body)
    {
        if (method.Signature?.ReturnType is not { } returned) return null;

        var result = new CilInstruction(CilOpCodes.Ret);

        return returned.ElementType switch
        {
            ElementType.Void => [result],
            ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
                or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 =>
                [new CilInstruction(CilOpCodes.Ldc_I4, 0), result],
            ElementType.I8 or ElementType.U8 =>
                [new CilInstruction(CilOpCodes.Ldc_I4, 0), new CilInstruction(CilOpCodes.Conv_I8), result],
            ElementType.I or ElementType.U =>
                [new CilInstruction(CilOpCodes.Ldc_I4, 0), new CilInstruction(CilOpCodes.Conv_I), result],
            ElementType.R4 => [new CilInstruction(CilOpCodes.Ldc_R4, 0f), result],
            ElementType.R8 => [new CilInstruction(CilOpCodes.Ldc_R8, 0d), result],
            ElementType.String or ElementType.Object or ElementType.Class or ElementType.SzArray
                or ElementType.Array => [new CilInstruction(CilOpCodes.Ldnull), result],
            // Metadata uses different tags for a constructed value type and a class. A zeroed local is wrong for a
            // reference because initobj over it is not a default and cannot be lifted.
            ElementType.GenericInst when !returned.IsValueType =>
                [new CilInstruction(CilOpCodes.Ldnull), result],
            // A bare type parameter does not say whether it is a value or a reference type. Specialization could later
            // leave initobj over a reference and a refused clone loses the whole instantiation.
            ElementType.Var or ElementType.MVar => null,
            ElementType.ValueType or ElementType.GenericInst => ZeroReturn(returned, body, result),
            _ => null
        };
    }

    private static IReadOnlyList<CilInstruction> ZeroReturn(
        TypeSignature returned, CilMethodBody body, CilInstruction result)
    {
        var empty = body.Declare(new CilLocalVariable(returned));

        return
        [
            new CilInstruction(CilOpCodes.Ldloca, empty),
            new CilInstruction(CilOpCodes.Initobj, returned.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Ldloc, empty),
            result
        ];
    }
}
