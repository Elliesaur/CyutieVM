using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Hides values of an emitted engine under words of its own image from where each is made to every use of it. A
///     changed image brings back another value.
/// </summary>
internal sealed class EngineLiveMasks : IProtectionStage
{
    private const string Purpose = "engine-live/v1";

    private const int MostUses = 8;

    private const int MostUsesInHotBody = 3;

    /// <summary>
    ///     The most routines that run often and hide a value. Each lookup there costs time in every step.
    /// </summary>
    private const int MostHotBodies = 24;

    private const int FewestHotBodies = 4;

    /// <summary>
    ///     The fewest instructions a routine that runs often may have. A lookup would be most of a shorter one.
    /// </summary>
    private const int LeastInHotBody = 400;

    private const int HotOneIn = 8;

    private const int MostWrites = 4;

    /// <summary>The most routines that find the image from an address the runtime returns.</summary>
    private const int MostAnchors = 96;

    private const int InHotBody = 1;

    private const int InOtherBody = 3;

    private readonly ImageReading? _reading;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<MethodDefinition> _unreached;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;

    public EngineLiveMasks(EnginePredicates predicates)
    {
        _reading = predicates.Reading;
        _words = predicates.Words;
        _unreached = predicates.Unreached;
        _outsideLoops = predicates.OutsideLoops;
    }

    public string Name => "engine live masks";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_reading is null) return injected;

        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey(Purpose, 4)));
        var methods = injected.Methods();
        var hot = HotBodies.Find(methods, _outsideLoops);

        // An unreached method is dropped later. No routine may refer to it.
        MethodDefinition[] kept = [.. methods.Where(method => !_unreached.Contains(method))];
        var order = kept.ToArray();
        draw.Shuffle(order);
        var mostHot = Math.Clamp(hot.Count / HotOneIn, FewestHotBodies, MostHotBodies);
        var hotBodies = 0;
        foreach (var method in order)
        {
            var isHot = hot.Contains(method);
            if (isHot && (hotBodies == mostHot || method.CilMethodBody?.Instructions.Count < LeastInHotBody)) continue;
            if (_reading.Slices.Reads(method)
                || method.CilMethodBody is not { Instructions.Count: <= EngineBodies.Largest })
                continue;
            if (BodyEdit.Open(method) is not { } edit) continue;

            var values = isHot
                ? Choose(edit.Body, method, draw, InHotBody, MostUsesInHotBody)
                : Choose(edit.Body, method, draw, InOtherBody, MostUses);
            if (values.Count == 0)
            {
                edit.Close();

                continue;
            }

            if (!edit.Replace(Hide(edit, values, _reading, isHot ? [] : kept, draw))) continue;

            _reading.Placed.Add(method);
            if (isHot) hotBodies++;
        }

        return injected;
    }

    // A local that contains a key word is excluded. Later rounds read it again without knowing what hides it here.
    private List<CilLocalVariable> Choose(
        CilMethodBody body, MethodDefinition method, Random draw, int most, int mostUses)
    {
        Dictionary<CilLocalVariable, (int Writes, int Uses, bool Escapes)> seen = [];
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is not CilLocalVariable local) continue;

            var (writes, uses, escapes) = seen.GetValueOrDefault(local);
            seen[local] = instruction.OpCode.Code switch
            {
                CilCode.Stloc => (writes + 1, uses, escapes),
                CilCode.Ldloc => (writes, uses + 1, escapes),
                _ => (writes, uses, true)
            };
        }

        var found = seen
            .Where(one => one.Key.VariableType.ElementType is ElementType.I8 or ElementType.U8
                          && one.Value is { Escapes: false, Writes: >= 1 and <= MostWrites, Uses: >= 1 }
                          && one.Value.Uses <= mostUses
                          && _words?.IsStored(method, one.Key) is not true)
            .Select(one => one.Key)
            .OrderBy(local => local.Index)
            .ToArray();
        draw.Shuffle(found);

        return [.. found.Take(most)];
    }

    // A routine that runs often finds the image from its table. An address from the runtime is kept under a handle that
    // would cost time to remove at every entry.
    private static List<CilInstruction> Hide(
        BodyEdit edit, IReadOnlyList<CilLocalVariable> values, ImageReading reading,
        IReadOnlyList<MethodDefinition> methods, Random draw)
    {
        var hash = edit.Fresh(StackWidth.Wide);
        var plain = edit.Fresh(StackWidth.Wide);
        var table = reading.Live.Take(draw);
        var places = values.ToDictionary(value => value, _ => edit.Fresh(StackWidth.Wide));

        List<CilInstruction> il = [];
        Func<CilLocalVariable, IEnumerable<CilInstruction>> word = table.Word;
        if (methods.Count > 0 && reading.Anchors.Count < MostAnchors)
        {
            var (site, distance) = reading.Anchors.Add(methods, table, draw);
            var (found, anchor) = site.Write(edit, reading.Calls);
            il.AddRange(found);
            word = place => LiveTable.Word(place, anchor, distance);
        }

        foreach (var value in values)
            if (!IsWrittenFirst(edit.Body.Instructions, value))
                il.AddRange(
                [
                    .. word(places[value]), new CilInstruction(CilOpCodes.Stloc, value)
                ]);

        foreach (var instruction in edit.Body.Instructions)
        {
            il.Add(instruction);
            if (instruction.Operand is not CilLocalVariable local || !places.TryGetValue(local, out var place))
                continue;

            if (instruction.OpCode.Code is CilCode.Ldloc)
            {
                il.AddRange(table.Again(place, hash));
                il.Add(new CilInstruction(CilOpCodes.Xor));

                continue;
            }

            // The instruction itself stays in place to keep branches to it right.
            instruction.Operand = plain;
            il.AddRange(
            [
                .. table.Place(plain, place),
                .. word(place),
                new CilInstruction(CilOpCodes.Ldloc, plain),
                new CilInstruction(CilOpCodes.Xor),
                new CilInstruction(CilOpCodes.Stloc, local)
            ]);
        }

        return il;
    }

    // A local starts as zero and a hidden zero does not look like that.
    private static bool IsWrittenFirst(IReadOnlyList<CilInstruction> code, CilLocalVariable value)
    {
        foreach (var instruction in code)
        {
            if (instruction.Operand == value) return instruction.OpCode.Code is CilCode.Stloc;
            if (instruction.OpCode.FlowControl is not (CilFlowControl.Next or CilFlowControl.Call)) return false;
        }

        return false;
    }
}
