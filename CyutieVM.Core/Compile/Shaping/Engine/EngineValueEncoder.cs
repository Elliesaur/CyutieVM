using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Stores a chosen share of the integer locals of an emitted engine's bodies under an encoding made of key values.
/// </summary>
internal sealed class EngineValueEncoder : IProtectionStage
{
    private const string Purpose = "engine-encoding/v1";

    private const int MostLocals = 3;

    private const int MostAccesses = 8;

    private readonly EngineHardening _hardening;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<CilInstruction> _related;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;
    private IReadOnlySet<MethodDefinition> _hot = new HashSet<MethodDefinition>();
    private int _runs;

    public EngineValueEncoder(EngineHardening hardening, EnginePredicates predicates)
    {
        _hardening = hardening;

        _words = predicates.Words;
        _related = predicates.Related;
        _outsideLoops = predicates.OutsideLoops;
    }

    public string Name => "engine encoding";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_words is null || !_hardening.Expands || _hardening.EncodedPercent < 1) return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        var methods = injected.Methods();
        _hot = HotBodies.Find(methods, _outsideLoops);

        foreach (var method in methods) Encode(method, draw);

        return injected;
    }

    private void Encode(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return;
        if (body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var words = new BodyKeyWords(method, EngineEdgeHardener.CanAffordReads(_hot, _related, method, body) ? _words : null, edit);
        if (words.Choose(draw) is not { } keys)
        {
            edit.Close();

            return;
        }

        var module = method.DeclaringModule ?? throw new InvalidOperationException("This body belongs to no module.");
        var proving = EncodingKeys.Standalone(module);
        Dictionary<int, ValueEncoding> encodings = [];
        foreach (var local in Candidates(body, edit.Reading, _related))
        {
            if (_words!.IsStored(method, body.LocalVariables[local])) continue;
            if (encodings.Count >= MostLocals) break;
            if (draw.Next(100) >= _hardening.EncodedPercent) continue;

            var encoding = ValueEncoding.Draw(WholeLocals.IsWide(body.LocalVariables[local]), draw);
            if (encoding.Proves(proving, keys.First.Value, keys.Second.Value, draw))
                encodings[local] = encoding;
            else
                _hardening.Tally.RefuseEncoding();
        }

        if (encodings.Count == 0)
        {
            words.Commit(false);
            edit.Close();

            return;
        }

        List<int> accesses = [];
        for (var at = 0; at < code.Count; at++)
            if (LocalIndex(code[at]) is { } local && encodings.ContainsKey(local))
                accesses.Add(at);

        var held = words.Keys(keys.First, keys.Second, new ValueSources(method, body), accesses);

        List<CilInstruction> rebuilt = [];
        for (var at = 0; at < code.Count; at++)
        {
            var instruction = code[at];
            if (LocalIndex(instruction) is not { } local || !encodings.TryGetValue(local, out var encoding))
            {
                rebuilt.Add(instruction);

                continue;
            }

            if (instruction.IsLdloc())
            {
                rebuilt.Add(instruction);
                rebuilt.AddRange(encoding.Decode(held));

                continue;
            }

            // The first instruction of the encoding takes the place of the store to keep branches to it valid.
            var encode = encoding.Encode(held);
            var store = new CilInstruction(CilOpCodes.Stloc, body.LocalVariables[local]);
            instruction.OpCode = encode[0].OpCode;
            instruction.Operand = encode[0].Operand;
            rebuilt.Add(instruction);
            rebuilt.AddRange(encode.Skip(1));
            rebuilt.Add(store);
        }

        var replaced = edit.Replace(words.Rebuilt(rebuilt));
        words.Commit(replaced);
        if (replaced) _hardening.Tally.Encode(encodings.Count);
    }

    private static List<int> Candidates(
        CilMethodBody body, StackReading reading, IReadOnlySet<CilInstruction> related)
    {
        var locals = body.LocalVariables.Count;
        var assignment = new LocalAssignment(body);
        var accesses = new int[locals];
        var stores = new int[locals];
        var barred = new bool[locals];
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
            {
                barred[instruction.GetLocalVariableIndex()] = true;

                continue;
            }

            if (LocalIndex(instruction) is not { } local) continue;

            accesses[local]++;
            if (instruction.IsStloc()) stores[local]++;
            if (!reading.Reaches(at) || related.Contains(instruction)
                || (instruction.IsLdloc() && !assignment.IsAssigned(at, local)))
                barred[local] = true;
        }

        List<int> found = [];
        for (var local = 0; local < locals; local++)
            if (!barred[local] && stores[local] > 0 && accesses[local] > stores[local] && accesses[local] <= MostAccesses
                && WholeLocals.IsWhole(body.LocalVariables[local]))
                found.Add(local);

        return found;
    }

    private static int? LocalIndex(CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsStloc() ? instruction.GetLocalVariableIndex() : null;
    }
}
