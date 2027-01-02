using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Splits the bodies of an emission into parts so no single body contains most of the engine.</summary>
internal static class BodySplitter
{
    private const int PartPercent = 6;

    private const int LargestPercent = 25;

    private const int MinimumBytes = 16384;

    /// <summary>Cuts every body that contains more than one part of this engine's IL into separate parts.</summary>
    public static void Spread(IlTarget target)
    {
        long whole = 0;
        List<MethodDefinition> bodies = [];
        foreach (var method in target.Declared.SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            whole += ByteSize(body);
            bodies.Add(method);
        }

        if (whole < MinimumBytes) return;

        var part = whole * PartPercent / 100;
        HashSet<MethodDefinition> left = [];
        foreach (var method in bodies)
            if (ByteSize(method.CilMethodBody!) > part && !Cut(target, method, part, left))
                left.Add(method);

        CheckLargest(target, left);
    }

    private static void CheckLargest(IlTarget target, IReadOnlySet<MethodDefinition> left)
    {
        long whole = 0;
        long held = 0;
        MethodDefinition? widest = null;
        foreach (var method in target.Declared.SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            var bytes = ByteSize(body);
            whole += bytes;
            if (bytes <= held || left.Contains(method)) continue;

            widest = method;
            held = bytes;
        }

        if (whole < MinimumBytes || widest is null || held * 100 <= whole * LargestPercent) return;

        var routine = target.GetImplemented(widest) ?? widest.Name?.ToString() ?? "a part";

        throw new EmissionException(
            $"'{routine}' contains {held} of this engine's {whole} IL bytes. That is {held * 100 / whole} per cent and "
            + $"a chosen shape allows {LargestPercent}. Sorting the artifact's members by size would find it.");
    }

    private static long ByteSize(CilMethodBody body)
    {
        long bytes = 0;
        foreach (var instruction in body.Instructions) bytes += instruction.Size;

        return bytes;
    }

    private static bool Cut(IlTarget target, MethodDefinition method, long part, ISet<MethodDefinition> left)
    {
        var body = method.CilMethodBody!;

        if (body.ExceptionHandlers.Count > 0) return false;

        var code = body.Instructions;
        code.CalculateOffsets();

        // Expanded first so a branch to a destination in another part is wide enough to reach it. Each part is
        // narrowed again once written.
        code.ExpandMacros();
        code.CalculateOffsets();

        var whole = new SplitBody([.. code]);
        if (whole.TakesAddress()) return false;

        var cuts = whole.Cuts(body, part);
        if (cuts.Count == 0) return false;

        var parts = Parts(target, method, whole, cuts);
        CollectEntries(parts, whole);
        WriteParts(parts, whole);
        RedirectBranches(parts, whole);

        foreach (var held in parts)
        {
            held.Body.Instructions.CalculateOffsets();
            held.Body.Instructions.OptimizeMacros();
            if (ByteSize(held.Body) > part) left.Add(held.Method);
        }

        return true;
    }

    private static List<SplitPart> Parts(
        IlTarget target, MethodDefinition method, SplitBody whole, List<int> cuts)
    {
        var module = target.Holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");

        var signature = method.Signature
                        ?? throw new EmissionException("A part is cut from a body and this one has no signature.");

        List<SplitPart> parts = [new SplitPart(method, method.CilMethodBody!, 0, cuts[0])];
        for (var at = 0; at < cuts.Count; at++)
        {
            TypeSignature[] taken = [.. signature.ParameterTypes, module.CorLibTypeFactory.Int32];
            var next = new MethodDefinition(
                target.NextName(),
                EngineAccess.Member,
                MethodSignature.CreateStatic(signature.ReturnType, taken));

            target.Holder.Methods.Add(next);
            target.Current(next, $"{target.GetImplemented(method) ?? "a body"} part {at + 1}");
            var body = new CilMethodBody { InitializeLocals = true };
            next.CilMethodBody = body;
            foreach (var local in method.CilMethodBody!.LocalVariables)
                body.LocalVariables.Add(new CilLocalVariable(local.VariableType));

            parts.Add(
                new SplitPart(next, body, cuts[at], at + 1 < cuts.Count ? cuts[at + 1] : whole.Count));
        }

        return parts;
    }

    private static void CollectEntries(List<SplitPart> parts, SplitBody whole)
    {
        foreach (var part in parts) part.AddEntry(whole.At(part.From));

        for (var at = 0; at < whole.Count; at++)
        foreach (var next in whole.Successors(at))
        {
            var from = PartIndexAt(parts, at);
            var into = PartIndexAt(parts, next);
            if (from != into) parts[into].AddEntry(whole.At(next));
        }
    }

    private static int PartIndexAt(List<SplitPart> parts, int at)
    {
        for (var part = 0; part < parts.Count; part++)
            if (at >= parts[part].From && at < parts[part].Until)
                return part;

        throw new EmissionException($"Position {at} of this body lands in no part of it.");
    }

    private static void WriteParts(List<SplitPart> parts, SplitBody whole)
    {
        var first = parts[0];
        first.Body.Instructions.Clear();
        for (var at = first.From; at < first.Until; at++) first.Body.Instructions.Add(whole.At(at));

        for (var part = 1; part < parts.Count; part++)
        {
            var held = parts[part];
            var code = held.Body.Instructions;
            code.Add(new CilInstruction(CilOpCodes.Ldarg, held.Method.Parameters[^1]));
            code.Add(new CilInstruction(CilOpCodes.Switch, held.Dispatch()));
            code.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(held.Entry(0))));
            for (var at = held.From; at < held.Until; at++) code.Add(whole.At(at));

            RemapOperands(held, first.Method.Parameters.Count);
        }
    }

    private static void RemapOperands(SplitPart held, int taken)
    {
        foreach (var instruction in held.Body.Instructions)
            switch (instruction.Operand)
            {
                case CilLocalVariable local:
                    instruction.Operand = held.Body.LocalVariables[local.Index];

                    break;

                case Parameter parameter when parameter.Index < taken:
                    instruction.Operand = held.Method.Parameters[parameter.Index];

                    break;
            }
    }

    private static void RedirectBranches(List<SplitPart> parts, SplitBody whole)
    {
        for (var at = 0; at < whole.Count; at++)
        {
            var from = PartIndexAt(parts, at);
            var instruction = whole.At(at);
            if (instruction.Operand is IList<ICilLabel> table)
            {
                for (var arm = 0; arm < table.Count; arm++)
                    if (StubFor(parts, whole, from, table[arm]) is { } stub)
                        table[arm] = stub;

                continue;
            }

            if (instruction.Operand is not ICilLabel destination) continue;
            if (StubFor(parts, whole, from, destination) is not { } entered) continue;

            instruction.Operand = entered;
        }
    }

    private static ICilLabel? StubFor(
        List<SplitPart> parts, SplitBody whole, int from, ICilLabel destination)
    {
        if (whole.PositionOf(destination) is not { } at) return null;

        var into = PartIndexAt(parts, at);
        if (into == from) return null;

        return parts[from].StubTo(parts[into], parts[into].Ordinal(whole.At(at)));
    }

    private sealed class SplitBody
    {
        private readonly List<CilInstruction> _code;
        private readonly Dictionary<CilInstruction, int> _at = new(ReferenceComparer.Instance);

        public SplitBody(List<CilInstruction> code)
        {
            _code = code;
            for (var at = 0; at < code.Count; at++) _at[code[at]] = at;
        }

        public int Count => _code.Count;

        public CilInstruction At(int position) => _code[position];

        public int? PositionOf(ICilLabel destination)
        {
            return destination is CilInstructionLabel { Instruction: { } instruction }
                   && _at.TryGetValue(instruction, out var at)
                ? at
                : null;
        }

        /// <summary>Returns whether this body takes the address of a local or writes an argument.</summary>
        public bool TakesAddress()
        {
            foreach (var instruction in _code)
                if (instruction.IsStarg()
                    || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga
                        or CilCode.Ldarga_S)
                    return true;

            return false;
        }

        /// <summary>Returns the successors of a position. Branch destinations come before the fall through.</summary>
        public IEnumerable<int> Successors(int at)
        {
            return CilFlow.Positions(_code, at);
        }

        /// <summary>
        /// Returns the positions to cut this body at. Each is at least a part's worth of IL after the previous one.
        /// </summary>
        public List<int> Cuts(CilMethodBody body, long part)
        {
            var heights = StackHeights.Of(body);
            if (heights.Conflicted) return [];

            var live = LiveLocals();
            var crossed = InLoops();
            var carriesStack = Crossed(next => heights.At(next) is not (0 or null));
            var carriesLocals = Crossed(next => live[next].Count > 0);

            List<int> cuts = [];
            long held = 0;
            for (var at = 0; at + 1 < _code.Count; at++)
            {
                held += _code[at].Size;
                if (held <= part) continue;

                var next = at + 1;
                if (heights.At(next) is not 0 || live[next].Count > 0 || crossed[next]) continue;
                if (carriesStack[next] || carriesLocals[next]) continue;
                if (CilFlow.FallsThrough(_code[at])) continue;

                cuts.Add(next);
                held = 0;
            }

            return cuts;
        }

        private List<HashSet<int>> LiveLocals()
        {
            List<HashSet<int>> live = [];
            for (var at = 0; at < _code.Count; at++) live.Add([]);

            var moved = true;
            while (moved)
            {
                moved = false;
                for (var at = _code.Count - 1; at >= 0; at--)
                {
                    HashSet<int> after = [];
                    foreach (var next in Successors(at)) after.UnionWith(live[next]);

                    if (Defines(_code[at]) is { } defined) after.Remove(defined);
                    if (Uses(_code[at]) is { } used) after.Add(used);

                    if (after.SetEquals(live[at])) continue;

                    live[at] = after;
                    moved = true;
                }
            }

            return live;
        }

        // A part starts with an empty stack and empty locals. Nothing may jump over a cut and take a value along.
        private bool[] Crossed(Func<int, bool> takesValue)
        {
            var opened = new int[_code.Count + 1];
            for (var at = 0; at < _code.Count; at++)
            foreach (var next in Successors(at))
            {
                if (next <= at || !takesValue(next)) continue;

                opened[at + 1]++;
                opened[next + 1]--;
            }

            var crossed = new bool[_code.Count];
            var open = 0;
            for (var at = 0; at < _code.Count; at++)
            {
                open += opened[at];
                crossed[at] = open > 0;
            }

            return crossed;
        }

        private bool[] InLoops()
        {
            var opened = new int[_code.Count + 1];
            for (var at = 0; at < _code.Count; at++)
            foreach (var next in Successors(at))
            {
                if (next > at) continue;

                opened[next + 1]++;
                opened[at + 1]--;
            }

            var crossed = new bool[_code.Count];
            var open = 0;
            for (var at = 0; at < _code.Count; at++)
            {
                open += opened[at];
                crossed[at] = open > 0;
            }

            return crossed;
        }
    }

    private static int? Uses(CilInstruction instruction)
    {
        return instruction.IsLdloc() ? instruction.GetLocalVariableIndex() : null;
    }

    private static int? Defines(CilInstruction instruction)
    {
        return instruction.IsStloc() ? instruction.GetLocalVariableIndex() : null;
    }

    private sealed class ReferenceComparer : IEqualityComparer<CilInstruction>
    {
        public static readonly ReferenceComparer Instance = new();

        public bool Equals(CilInstruction? left, CilInstruction? right) => ReferenceEquals(left, right);

        public int GetHashCode(CilInstruction instruction) =>
            RuntimeHelpers.GetHashCode(instruction);
    }

    private sealed class SplitPart
    {
        private readonly List<CilInstruction> _entries = [];
        private readonly Dictionary<(SplitPart Into, int Entry), ICilLabel> _stubs = new();

        public SplitPart(MethodDefinition method, CilMethodBody body, int from, int until)
        {
            Method = method;
            Body = body;
            From = from;
            Until = until;
        }

        public MethodDefinition Method { get; }

        public CilMethodBody Body { get; }

        public int From { get; }

        public int Until { get; }

        public void AddEntry(CilInstruction entry)
        {
            if (Ordinal(entry) < 0) _entries.Add(entry);
        }

        /// <summary>
        /// Returns the ordinal of an entry of this part. A negative value means the position is not an entry.
        /// </summary>
        public int Ordinal(CilInstruction entry)
        {
            for (var at = 0; at < _entries.Count; at++)
                if (ReferenceEquals(_entries[at], entry))
                    return at;

            return -1;
        }

        public CilInstruction Entry(int ordinal) => _entries[ordinal];

        public IList<ICilLabel> Dispatch()
        {
            List<ICilLabel> destinations = [];
            foreach (var entry in _entries) destinations.Add(new CilInstructionLabel(entry));

            return destinations;
        }

        /// <summary>Returns the label of a stub that calls another part at one of its entries.</summary>
        public ICilLabel StubTo(SplitPart into, int entry)
        {
            if (_stubs.TryGetValue((into, entry), out var stub)) return stub;

            var code = Body.Instructions;
            var stands = new CilInstruction(CilOpCodes.Nop);
            code.Add(stands);
            var taken = into.Method.Parameters.Count - 1;
            for (var at = 0; at < taken; at++)
                code.Add(new CilInstruction(CilOpCodes.Ldarg, Method.Parameters[at]));

            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, entry));
            code.Add(new CilInstruction(CilOpCodes.Call, into.Method));
            code.Add(new CilInstruction(CilOpCodes.Ret));

            var label = new CilInstructionLabel(stands);
            _stubs[(into, entry)] = label;

            return label;
        }
    }
}
