using CyutieVM.Core.Select;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Rewrites the opcodes of a finished instruction stream by region and offset.</summary>
internal static class OpcodeRewrite
{
    internal static Instruction[] Map(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regions,
        Func<Opcode, int, int, Opcode> rewrite)
    {
        if (regions.Count == 0 || regions[0] != 0)
            throw new ArgumentException("A region table starts at zero.", nameof(regions));

        var result = new Instruction[code.Count];
        var region = 0;
        for (var i = 0; i < code.Count; i++)
        {
            while (region + 1 < regions.Count && regions[region + 1] <= i)
                region++;

            var written = rewrite(code[i].Op, region, i - regions[region]);
            result[i] = Isa.Under(written, code[i]);
        }

        return result;
    }
}
