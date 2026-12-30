using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Values;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Instructions;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile;

internal static class ProgramLinker
{
    public static CompiledMethod Link(
        IReadOnlyList<int> order,
        IReadOnlyList<GeneratedCode> generated,
        IReadOnlyList<int> baseAddress,
        int length,
        string entryName)
    {
        var cursor = length;

        // Every address an indirect jump can reach: call returns, method addresses in dispatch vectors and handler
        // blocks in frame descriptors.
        SortedSet<int> indirectEntries = [];

        // An always taken edge cannot be recovered from the instructions.
        SortedSet<int> alwaysTaken = [];

        List<IReadOnlyList<int>> dispersedCopies = [];

        var combined = new List<Instruction>(cursor);
        foreach (var methodIndex in order)
        {
            var code = generated[methodIndex];
            // A direct call patches both its jump target and its RA immediate. An indirect virtual call patches only
            // the RA because it jumps through a register that already contains the address.
            var byJump = code.Fixups.Where(f => !f.Indirect).ToDictionary(f => f.JumpInstructionIndex);
            var byRa = code.Fixups.ToDictionary(f => f.RaInstructionIndex);
            var byMethodAddr = code.MethodAddresses.ToDictionary(f => f.InstructionIndex);
            var byCodeAddr = code.CodeAddresses.ToDictionary(f => f.InstructionIndex);
            var haltJumps = new HashSet<int>(code.HaltJumpInstructionIndices);
            foreach (var group in code.DispersedCopies)
            {
                var relocated = new int[group.Count];
                for (var copy = 0; copy < group.Count; copy++)
                {
                    relocated[copy] = baseAddress[methodIndex] + group[copy];
                    indirectEntries.Add(relocated[copy]);
                }

                dispersedCopies.Add(relocated);
            }

            foreach (var jump in code.AlwaysTakenJumps)
                alwaysTaken.Add(baseAddress[methodIndex] + jump);

            for (var i = 0; i < code.Code.Length; i++)
            {
                var ins = code.Code[i];
                if (haltJumps.Contains(i))
                {
                    combined.Add(Isa.Retarget(ins, Operand.TargetAddr(cursor)));
                }
                else if (byJump.TryGetValue(i, out var jumpFixup))
                {
                    combined.Add(Isa.Retarget(ins, Operand.TargetAddr(baseAddress[jumpFixup.CalleeMethodIndex])));
                }
                else if (byRa.TryGetValue(i, out var raFixup))
                {
                    var absoluteReturn = baseAddress[methodIndex] + raFixup.LocalReturnIndex;
                    indirectEntries.Add(absoluteReturn);
                    combined.Add(Isa.Rewrite(ins, Operand.Imm(Value.I64(absoluteReturn))));
                }
                else if (byMethodAddr.TryGetValue(i, out var addrFixup))
                {
                    indirectEntries.Add(baseAddress[addrFixup.MethodIndex]);
                    combined.Add(Isa.Rewrite(ins, Operand.Imm(Value.I64(baseAddress[addrFixup.MethodIndex]))));
                }
                else if (byCodeAddr.TryGetValue(i, out var codeAddrFixup))
                {
                    // The unwinder jumps to this address indirectly.
                    indirectEntries.Add(baseAddress[methodIndex] + codeAddrFixup.LocalAddress);
                    combined.Add(Isa.Rewrite(
                        ins, Operand.Imm(Value.I64(baseAddress[methodIndex] + codeAddrFixup.LocalAddress))));
                }
                else if (ins.Dst.Kind == OperandKind.Target && !ins.Dst.IsIndirect)
                {
                    combined.Add(Isa.Retarget(
                        ins, Operand.TargetAddr(ins.Dst.Offset + baseAddress[methodIndex])));
                }
                else
                {
                    combined.Add(ins);
                }
            }
        }

        List<int> programRegions = [];
        foreach (var methodIndex in order)
        foreach (var start in generated[methodIndex].BlockStarts)
            if (generated[methodIndex].Code.Length > 0)
                programRegions.Add(baseAddress[methodIndex] + start);
        programRegions.Sort();

        return new CompiledMethod
        {
            Name = entryName,
            Code = [.. combined],
            Handlers = new HandlerTable { Entries = [] },
            BlockStarts = [.. programRegions.Distinct()],
            IndirectEntryPoints = [.. indirectEntries],
            AlwaysTakenJumps = [.. alwaysTaken],
            DispersedCopies = dispersedCopies
        };
    }
}
