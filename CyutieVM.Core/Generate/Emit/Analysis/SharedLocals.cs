using System.Numerics;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Shares one local between locals that are never live together. The busiest go first.</summary>
internal static class SharedLocals
{
    public static void Share(IEnumerable<TypeDefinition> declared)
    {
        foreach (var method in declared.SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body)
                Share(body);
    }

    private static void Share(CilMethodBody body)
    {
        var locals = body.LocalVariables;
        if (locals.Count < 2) return;

        var into = new BodyReading(body).Assigned();

        // Short forms encode a local's position and positions change. Every instruction that uses a local is rewritten.
        foreach (var instruction in body.Instructions)
            if (Named(instruction, locals) is { } local)
                Renamed(instruction, into[local]);

        for (var at = locals.Count - 1; at >= 0; at--)
            if (into[locals[at]] != locals[at])
                locals.RemoveAt(at);

        Ordered(body);
        body.Instructions.OptimizeMacros();
    }

    private static void Ordered(CilMethodBody body)
    {
        var named = new Dictionary<CilLocalVariable, int>(ReferenceEqualityComparer.Instance);
        foreach (var instruction in body.Instructions)
            if (instruction.Operand is CilLocalVariable local)
                named[local] = named.GetValueOrDefault(local) + 1;

        var locals = body.LocalVariables;
        List<CilLocalVariable> order = [.. locals.OrderByDescending(local => named.GetValueOrDefault(local))];
        locals.Clear();
        foreach (var local in order) locals.Add(local);
    }

    private static CilLocalVariable? Named(CilInstruction instruction, IList<CilLocalVariable> locals)
    {
        return instruction.IsLdloc() || instruction.IsStloc() || Addresses(instruction)
            ? instruction.GetLocalVariable(locals)
            : null;
    }

    private static void Renamed(CilInstruction instruction, CilLocalVariable local)
    {
        if (instruction.IsLdloc())
            instruction.ReplaceWith(CilOpCodes.Ldloc, local);
        else if (instruction.IsStloc())
            instruction.ReplaceWith(CilOpCodes.Stloc, local);
        else
            instruction.ReplaceWith(CilOpCodes.Ldloca, local);
    }

    private static bool Addresses(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S;
    }

    private sealed class BodyReading
    {
        private readonly CilMethodBody _body;
        private readonly BodyFlow _flow;
        private readonly IList<CilInstruction> _code;
        private readonly int _words;

        public BodyReading(CilMethodBody body)
        {
            _body = body;
            _flow = new BodyFlow(body);
            _code = body.Instructions;
            _words = _flow.Words;
        }

        /// <summary>Returns the local each local is folded into. It may be the local itself.</summary>
        public Dictionary<CilLocalVariable, CilLocalVariable> Assigned()
        {
            var locals = _body.LocalVariables;
            var live = Live();
            var kept = Keep(live);
            var clashes = Clashes(live);

            var into = new Dictionary<CilLocalVariable, CilLocalVariable>(ReferenceEqualityComparer.Instance);
            List<(CilLocalVariable Local, ulong[] Members)> slots = [];
            for (var index = 0; index < locals.Count; index++)
            {
                var local = locals[index];
                if (kept[index])
                {
                    into[local] = local;

                    continue;
                }

                var joined = false;
                foreach (var (held, members) in slots)
                {
                    if (!SignatureComparer.Default.Equals(held.VariableType, local.VariableType)) continue;
                    if (Meets(clashes[index], members)) continue;

                    members[index / 64] |= 1UL << index;
                    into[local] = held;
                    joined = true;

                    break;
                }

                if (joined) continue;

                var opened = new ulong[_words];
                opened[index / 64] |= 1UL << index;
                slots.Add((local, opened));
                into[local] = local;
            }

            return into;
        }

        private ulong[][] Live()
        {
            var live = new ulong[_code.Count][];
            for (var at = 0; at < _code.Count; at++) live[at] = new ulong[_words];

            var after = new ulong[_words];
            var moved = true;
            while (moved)
            {
                moved = false;
                for (var at = _code.Count - 1; at >= 0; at--)
                {
                    Out(at, live, after);
                    if (_flow.Writes(at) >= 0) after[_flow.Writes(at) / 64] &= ~(1UL << _flow.Writes(at));
                    if (_flow.Reads(at) >= 0) after[_flow.Reads(at) / 64] |= 1UL << _flow.Reads(at);

                    if (after.AsSpan().SequenceEqual(live[at])) continue;

                    after.AsSpan().CopyTo(live[at]);
                    moved = true;
                }
            }

            return live;
        }

        private bool[] Keep(ulong[][] live)
        {
            var locals = _body.LocalVariables;
            var kept = new bool[locals.Count];
            for (var index = 0; index < locals.Count; index++)
                kept[index] = locals[index].VariableType is PinnedTypeSignature
                              || (_code.Count > 0 && (live[0][index / 64] & (1UL << index)) != 0);

            foreach (var instruction in _code)
                if (Addresses(instruction))
                    kept[instruction.GetLocalVariableIndex()] = true;

            return kept;
        }

        private ulong[][] Clashes(ulong[][] live)
        {
            var count = _body.LocalVariables.Count;
            var clashes = new ulong[count][];
            for (var index = 0; index < count; index++) clashes[index] = new ulong[_words];

            var after = new ulong[_words];
            for (var at = 0; at < _code.Count; at++)
            {
                var written = _flow.Writes(at);
                if (written < 0) continue;

                Out(at, live, after);
                for (var word = 0; word < _words; word++)
                {
                    var bits = after[word];
                    clashes[written][word] |= bits;
                    while (bits != 0)
                    {
                        var other = word * 64 + BitOperations.TrailingZeroCount(bits);
                        clashes[other][written / 64] |= 1UL << written;
                        bits &= bits - 1;
                    }
                }
            }

            for (var index = 0; index < count; index++) clashes[index][index / 64] &= ~(1UL << index);

            return clashes;
        }

        private void Out(int at, ulong[][] live, ulong[] after)
        {
            Array.Clear(after);
            foreach (var next in _flow.Next(at))
            {
                var into = live[next];
                for (var word = 0; word < _words; word++) after[word] |= into[word];
            }
        }

        private static bool Meets(ulong[] left, ulong[] right)
        {
            for (var word = 0; word < left.Length; word++)
                if ((left[word] & right[word]) != 0)
                    return true;

            return false;
        }
    }
}
