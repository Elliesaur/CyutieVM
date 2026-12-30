using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Protection.Mba;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Hides a constant behind an expression that only a run can evaluate.</summary>
internal sealed class RuntimeMbaDiversifier : IProtectionStage
{
    private const string Purpose = "runtime-mba/v1";

    public string Name => "mba diversifier";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Diversify(injected, shaping.Keys);
        return injected;
    }

    public static int Diversify(IReadOnlyList<TypeDefinition> injected, KeySchedule keys)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, 4)));

        var bodies = injected.Methods();

        // A site outside loops runs once per call but a leaf called by the dispatch runs every turn. Both checks are
        // needed.
        var hot = HotBodies.Find(bodies);
        var hidden = 0;

        foreach (var method in bodies)
            if (!hot.Contains(method) && Hide(method, draw))
                hidden++;

        return hidden;
    }

    private static bool Hide(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body) return false;
        if (WholeParameters.Choose(method) is not var (x, y)) return false;

        var at = Site(body, draw);
        if (at < 0) return false;

        Span<byte> key = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(key, draw.NextInt64());
        if (ZeroIdentity.Draw(key) is not { } identity) return false;

        if (method.DeclaringModule is not { } module) return false;

        var pool = BitwiseBasis.Functions;
        var carrier = pool[draw.Next(pool.Length)];
        var expanded = draw.Next(identity.Terms.Count);

        var graph = new EGraph.EGraph();
        var first = graph.Add(new ENode(ENodeOp.Param, [], aux: 0));
        var second = graph.Add(new ENode(ENodeOp.Param, [], aux: 1));
        var term = graph.Add(new ENode(ENodeOp.Mul,
            [carrier.Build(graph, first, second), identity.Build(graph, first, second, expanded)]));

        var writer = new CilWriter(module, graph,
            [WholeParameters.Read(x), WholeParameters.Read(y)]);

        // Written at 64 bits because the combination is proven zero at that width. Truncating zero gives zero.
        List<CilInstruction> written = [.. writer.Write(term)];
        written.Add(new CilInstruction(CilOpCodes.Conv_I4));
        written.Add(new CilInstruction(CilOpCodes.Add));

        body.Declare(writer.Locals);

        // The load stays in place to keep branches and handlers bound to it. The instructions after it add to its
        // value.
        var instructions = body.Instructions;
        var constant = instructions[at].GetLdcI4Constant();
        instructions[at].OpCode = CilOpCodes.Ldc_I4;
        instructions[at].Operand = constant;
        for (var i = 0; i < written.Count; i++) instructions.Insert(at + 1 + i, written[i]);

        instructions.OptimizeMacros();
        return true;
    }

    private static int Site(CilMethodBody body, Random draw)
    {
        var instructions = body.Instructions;
        var enclosed = InsideRegion(body);

        List<int> loads = [];
        for (var index = 0; index < instructions.Count; index++)
            if (instructions[index].IsLdcI4() && !enclosed[index])
                loads.Add(index);

        return loads.Count == 0 ? -1 : loads[draw.Next(loads.Count)];
    }

    private static bool[] InsideRegion(CilMethodBody body)
    {
        var instructions = body.Instructions;
        var indexOf = new Dictionary<int, int>();
        for (var index = 0; index < instructions.Count; index++)
            indexOf[instructions[index].Offset] = index;

        var enclosed = new bool[instructions.Count];
        for (var index = 0; index < instructions.Count; index++)
            foreach (var label in instructions[index].Labels())
                if (indexOf.TryGetValue(label.Offset, out var target) && target < index)
                    for (var at = target; at <= index; at++)
                        enclosed[at] = true;

        return enclosed;
    }
}
