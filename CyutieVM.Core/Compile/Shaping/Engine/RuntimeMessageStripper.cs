using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeMessageStripper : IProtectionStage
{
    public string Name => "message stripper";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Strip(injected);
        return injected;
    }

    /// <summary>Blanks every literal the injected copy pushes into an exception.</summary>
    public static void Strip(IReadOnlyList<TypeDefinition> injected)
    {
        // Read before the renamer changes the names. The generated printing of a record contains its type name as a
        // literal. Printing is only diagnostic.
        var ownNames = new HashSet<string>(
            injected.SelfAndNested().Select(type => type.Name?.ToString() ?? string.Empty), StringComparer.Ordinal);

        foreach (var type in injected.SelfAndNested())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
            {
                // A record's generated printing contains its member names as literals that would reveal the token's
                // shape. Printing is only diagnostic in all of these types.
                if (IsPrinting(method))
                    foreach (var instruction in body.Instructions)
                        if (instruction.OpCode.Code == CilCode.Ldstr)
                            instruction.Operand = string.Empty;

                Blank(body.Instructions, ownNames);
            }
    }

    private static void Blank(CilInstructionCollection instructions, IReadOnlySet<string> ownNames)
    {
        foreach (var instruction in instructions)
            if (instruction.OpCode.Code == CilCode.Ldstr
                && instruction.Operand is string literal && ownNames.Contains(literal))
                instruction.Operand = string.Empty;

        for (var i = 0; i < instructions.Count; i++)
        {
            if (instructions[i].OpCode.Code != CilCode.Newobj) continue;
            if (instructions[i].Operand is not IMethodDescriptor constructor) continue;
            if (!IsException(constructor.DeclaringType)) continue;

            for (var back = i - 1; back >= 0 && back >= i - StraightLineWindow.Instructions; back--)
            {
                var instruction = instructions[back];
                if (instruction.IsBranch() || !CilFlow.FallsThrough(instruction)) break;

                if (instruction.OpCode.Code == CilCode.Ldstr)
                    instruction.Operand = string.Empty;
            }
        }
    }

    private static bool IsPrinting(MethodDefinition method)
    {
        return method.Name?.ToString() is "ToString" or "PrintMembers";
    }

    private static bool IsException(ITypeDescriptor? type)
    {
        return type?.Name?.EndsWith("Exception", StringComparison.Ordinal) == true;
    }
}
