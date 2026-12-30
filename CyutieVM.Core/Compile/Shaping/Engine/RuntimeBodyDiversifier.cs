using System.Buffers.Binary;
using System.Security.Cryptography;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives every injected body a shape of its own for this build by splitting one of its constants.</summary>
internal sealed class RuntimeBodyDiversifier : IProtectionStage
{
    private const string Purpose = "runtime-bodies/v1";

    private const string WrapperPurpose = "wrapper-bodies/v1";

    public string Name => "body diversifier";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Diversify(injected, shaping.Keys);
        return injected;
    }

    public static void Diversify(IReadOnlyList<TypeDefinition> injected, KeySchedule keys)
    {
        var draw = new ValueDraw(keys.Subkey(Purpose, 32));

        var bodies = injected.Methods();

        // A body reached from the dispatch loop runs on every turn and takes the shorter encoding.
        var hot = HotBodies.Find(bodies);

        foreach (var method in bodies)
            Splice(method, draw, !hot.Contains(method));
    }

    public static void DiversifyMethods(IReadOnlyList<MethodDefinition> methods, KeySchedule keys)
    {
        var draw = new ValueDraw(keys.Subkey(WrapperPurpose, 32));

        foreach (var method in methods)
            Splice(method, draw);
    }

    private static void Splice(MethodDefinition method, ValueDraw draw, bool expensive = true)
    {
        if (method.CilMethodBody is not { } body) return;

        var instructions = body.Instructions;
        List<int> loads = [];
        for (var index = 0; index < instructions.Count; index++)
            if (instructions[index].IsLdcI4())
                loads.Add(index);

        if (loads.Count == 0)
        {
            AddCancellingXors(method, body, draw);
            return;
        }

        if (method.DeclaringModule is not { } module) return;

        var at = loads[(int)(draw.Next() % (uint)loads.Count)];
        var value = instructions[at].GetLdcI4Constant();

        Span<byte> key = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(key, draw.Next() | ((ulong)draw.Next() << 32));
        BinaryPrimitives.WriteUInt64LittleEndian(key[8..], draw.Next() | ((ulong)draw.Next() << 32));

        IEncoding encoding = expensive
            ? new RotateAddEncoding()
            : new ComplementAddEncoding();

        var encoded = encoding.Encode(Value.I64(value), key);

        var graph = new EGraph.EGraph();
        var word = graph.Add(new ENode(ENodeOp.Param, [], aux: 0));
        var root = encoding.Decode(key).Build(graph, word, word);

        var writer = new CilWriter(module, graph,
            [[new CilInstruction(CilOpCodes.Ldc_I8, encoded.AsI64())]]);

        // Written at 64 bits because every encoding is a bijection over that width. It is then narrowed to the width of
        // the replaced load.
        List<CilInstruction> written = [.. writer.Write(root), new CilInstruction(CilOpCodes.Conv_I4)];
        body.Declare(writer.Locals);

        instructions[at].OpCode = written[0].OpCode;
        instructions[at].Operand = written[0].Operand;
        for (var i = 1; i < written.Count; i++) instructions.Insert(at + i, written[i]);

        // More instructions can push a branch target out of the reach of a short form. The writer refuses such a body
        // and does not widen the branch. The operand forms have to be chosen again.
        instructions.OptimizeMacros();
    }

    private static void AddCancellingXors(MethodDefinition method, CilMethodBody body, ValueDraw draw)
    {
        var instructions = body.Instructions;
        if (instructions.Count == 0) return;

        var last = instructions.Count - 1;
        if (instructions[last].OpCode.Code != CilCode.Ret) return;

        var returned = method.Signature?.ReturnType.ElementType;
        var wide = returned is ElementType.I8 or ElementType.U8;
        var narrow = returned is ElementType.I1 or ElementType.U1 or ElementType.I2
            or ElementType.U2 or ElementType.I4 or ElementType.U4 or ElementType.Boolean
            or ElementType.Char;

        if (!wide && !narrow) return;

        var value = unchecked((int)draw.Next());
        for (var i = 0; i < 2; i++)
        {
            instructions.Insert(last + i * 2, wide
                ? new CilInstruction(CilOpCodes.Ldc_I8, (long)value)
                : new CilInstruction(CilOpCodes.Ldc_I4, value));
            instructions.Insert(last + i * 2 + 1, new CilInstruction(CilOpCodes.Xor));
        }

        instructions.OptimizeMacros();
    }

    private sealed class ValueDraw
    {
        private readonly byte[] _key;
        private int _count;

        internal ValueDraw(byte[] key)
        {
            _key = key;
        }

        internal uint Next()
        {
            Span<byte> counter = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(counter, _count++);

            Span<byte> chosen = stackalloc byte[32];
            HMACSHA256.HashData(_key, counter, chosen);

            return BinaryPrimitives.ReadUInt32LittleEndian(chosen);
        }
    }
}
