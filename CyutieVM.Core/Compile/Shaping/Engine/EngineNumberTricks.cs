using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.ParserTricks.Numbers;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class EngineNumberTricks : IProtectionStage
{
    private const string Purpose = "engine-number-tricks/v1";

    private const int MostInBody = 6;

    private readonly IReadOnlyList<NumberTrick> _tricks;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<MethodDefinition> _unreached;
    private readonly HashSet<MethodDefinition> _written = new(ReferenceEqualityComparer.Instance);

    public EngineNumberTricks(IReadOnlyList<NumberTrick> tricks, EnginePredicates predicates)
    {
        _tricks = tricks;
        _words = predicates.Words;
        _unreached = predicates.Unreached;
    }

    public string Name => "engine number tricks";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_tricks.Count == 0) return injected;

        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey(Purpose, sizeof(int))));
        foreach (var method in injected.Methods())
            if (!_unreached.Contains(method) && _written.Add(method))
                Write(method, draw);

        return injected;
    }

    private void Write(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { Instructions.Count: <= EngineBodies.Largest } body) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var sizes = new AllocationSizes(body);
        var found = Enumerable.Range(0, code.Count - 1).Where(at => IsNumber(code[at]) && edit.Reading.Reaches(at)
                                                                    && !(_words?.Opens(code[at]) ?? false)
                                                                    && !sizes.Sizes(code[at])).ToArray();
        draw.Shuffle(found);
        var written = found.Take(MostInBody).ToDictionary(
            at => at, at => _tricks[draw.Next(_tricks.Count)].Write(edit, code[at], code[at + 1], draw));
        if (written.Count == 0)
        {
            edit.Close();

            return;
        }

        List<CilInstruction> rebuilt = [];
        for (var at = 0; at < code.Count; at++)
        {
            rebuilt.Add(code[at]);
            if (written.TryGetValue(at, out var rest)) rebuilt.AddRange(rest);
        }

        edit.Replace(rebuilt);
    }

    private static bool IsNumber(CilInstruction load)
    {
        return load.OpCode.Code is CilCode.Ldc_I8 || (load.IsLdcI4() && load.GetLdcI4Constant() is > 1 or < -1);
    }
}
