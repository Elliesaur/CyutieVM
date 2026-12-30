using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Dispatch;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Rewrites the opcode bytes of a finished instruction stream for <see cref="KeyedDispatch" />.</summary>
internal static class KeyedDispatchEncoder
{
    public static Instruction[] Encode(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regions,
        KeyedDispatch scheme)
    {
        return OpcodeRewrite.Map(code, regions, (semantic, region, offset) => (Opcode)scheme.Encode(semantic, region, offset));
    }

    public static Instruction[] Decode(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regions,
        KeyedDispatch scheme)
    {
        return OpcodeRewrite.Map(code, regions, (raw, region, offset) => scheme.Resolve((byte)raw, region, offset));
    }
}
