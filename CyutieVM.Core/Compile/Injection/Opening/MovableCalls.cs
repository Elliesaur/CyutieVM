using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Injection.Opening;

/// <summary>Determines which calls a statement may contain and still be moved.</summary>
internal sealed class MovableCalls
{
    private const int MostDepth = 6;

    private readonly Dictionary<MethodDefinition, CallEffect> _effects = [];
    private readonly HashSet<MethodDefinition> _reading = [];

    internal CallEffect Classify(IMethodDescriptor? callee)
    {
        if (MemoryIntrinsic.IsPeek(callee)) return CallEffect.Settled;
        if (callee is not MethodDefinition method) return CallEffect.Refused;

        return Classify(method, MostDepth);
    }

    /// <summary>Determines whether an opcode prevents this pass from handling a statement containing it.</summary>
    internal static bool Refuses(CilCode code)
    {
        return Writes(code) || Escapes(code)
                            || code is CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S;
    }

    private static bool Writes(CilCode code)
    {
        return code is CilCode.Stfld or CilCode.Stsfld or CilCode.Stobj or CilCode.Cpobj
            or CilCode.Cpblk or CilCode.Initblk or CilCode.Initobj
            or CilCode.Stind_I or CilCode.Stind_I1 or CilCode.Stind_I2 or CilCode.Stind_I4
            or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8 or CilCode.Stind_Ref
            or CilCode.Stelem or CilCode.Stelem_I or CilCode.Stelem_I1 or CilCode.Stelem_I2
            or CilCode.Stelem_I4 or CilCode.Stelem_I8 or CilCode.Stelem_R4 or CilCode.Stelem_R8
            or CilCode.Stelem_Ref;
    }

    private static bool Escapes(CilCode code)
    {
        return code is CilCode.Throw or CilCode.Rethrow or CilCode.Calli
            or CilCode.Newobj or CilCode.Newarr or CilCode.Localloc or CilCode.Box;
    }

    /// <summary>Determines whether an opcode reads a field, a static or memory.</summary>
    internal static bool Observes(CilCode code)
    {
        return code is CilCode.Ldfld or CilCode.Ldflda or CilCode.Ldsfld or CilCode.Ldsflda
            or CilCode.Ldobj or CilCode.Ldlen or CilCode.Ldelema
            or CilCode.Ldind_I or CilCode.Ldind_I1 or CilCode.Ldind_I2 or CilCode.Ldind_I4
            or CilCode.Ldind_I8 or CilCode.Ldind_R4 or CilCode.Ldind_R8 or CilCode.Ldind_Ref
            or CilCode.Ldind_U1 or CilCode.Ldind_U2 or CilCode.Ldind_U4
            or CilCode.Ldelem or CilCode.Ldelem_I or CilCode.Ldelem_I1 or CilCode.Ldelem_I2
            or CilCode.Ldelem_I4 or CilCode.Ldelem_I8 or CilCode.Ldelem_R4 or CilCode.Ldelem_R8
            or CilCode.Ldelem_Ref or CilCode.Ldelem_U1 or CilCode.Ldelem_U2 or CilCode.Ldelem_U4;
    }

    private CallEffect Classify(MethodDefinition method, int depth)
    {
        if (_effects.TryGetValue(method, out var settled)) return settled;
        if (depth <= 0 || !_reading.Add(method)) return CallEffect.Refused;

        try
        {
            var result = Read(method, depth);
            _effects[method] = result;
            return result;
        }
        finally
        {
            _reading.Remove(method);
        }
    }

    private CallEffect Read(MethodDefinition method, int depth)
    {
        if (method.CilMethodBody is not { } body) return CallEffect.Refused;

        var reads = false;
        foreach (var instruction in body.Instructions)
        {
            var code = instruction.OpCode.Code;
            if (Refuses(code)) return CallEffect.Refused;
            if (Observes(code)) reads = true;

            if (code is not (CilCode.Call or CilCode.Callvirt)) continue;

            var nested = instruction.Operand is IMethodDescriptor callee
                ? NestedEffect(callee, depth)
                : CallEffect.Refused;

            if (nested == CallEffect.Refused) return CallEffect.Refused;
            if (nested == CallEffect.Reads) reads = true;
        }

        return reads ? CallEffect.Reads : CallEffect.Settled;
    }

    private CallEffect NestedEffect(IMethodDescriptor callee, int depth)
    {
        if (MemoryIntrinsic.IsPeek(callee)) return CallEffect.Settled;

        return callee is MethodDefinition resolved
            ? Classify(resolved, depth - 1)
            : CallEffect.Refused;
    }
}
