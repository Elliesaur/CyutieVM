using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>Finds the methods that a program calls in a loop, by themselves or through a delegate.</summary>
internal static class RepeatedMethods
{
    public static HashSet<MethodDefinition> Of(IReadOnlyList<MethodDefinition> program)
    {
        HashSet<MethodDefinition> repeated = [];
        foreach (var method in program)
        {
            var code = method.CilMethodBody!.Instructions;
            code.CalculateOffsets();
            var loops = CilFlow.Loops(code);
            foreach (var instruction in code)
            {
                if (instruction.Operand is not MethodDefinition called) continue;

                if (instruction.OpCode.Code is CilCode.Ldftn or CilCode.Ldvirtftn
                    || ReferenceEquals(called, method)
                    || loops.Any(loop => loop.Contains(instruction.Offset)))
                    repeated.Add(called);
            }
        }

        return repeated;
    }
}
