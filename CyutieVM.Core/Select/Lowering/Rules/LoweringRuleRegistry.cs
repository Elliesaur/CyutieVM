using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select.Lowering.Rules;

/// <summary>Maps a CIL opcode to the rules that lower it and picks one per site.</summary>
internal sealed class LoweringRuleRegistry
{
    private readonly Dictionary<CilCode, List<ILoweringRule>> _rules = [];

    internal LoweringRuleRegistry Register(ILoweringRule rule)
    {
        foreach (var opcode in rule.Opcodes)
        {
            if (!_rules.TryGetValue(opcode, out var claimants))
                _rules[opcode] = claimants = [];
            claimants.Add(rule);
        }

        return this;
    }

    internal bool Handles(CilCode opcode)
    {
        return _rules.ContainsKey(opcode);
    }

    internal ILoweringRule? Rule(CilCode opcode, ReadOnlySpan<byte> siteKey)
    {
        if (!_rules.TryGetValue(opcode, out var claimants)) return null;
        if (claimants.Count == 1 || siteKey.Length < 8) return claimants[0];

        var index = BinaryPrimitives.ReadUInt64LittleEndian(siteKey) % (ulong)claimants.Count;
        return claimants[(int)index];
    }

    /// <summary>Returns the registered rules in registration order without duplicates.</summary>
    internal IReadOnlyList<ILoweringRule> Rules()
    {
        List<ILoweringRule> all = [];
        foreach (var claimants in _rules.Values)
        foreach (var rule in claimants)
            if (!all.Contains(rule))
                all.Add(rule);
        return all;
    }
}
