using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites every argument a <c>finally</c> touches into a local of its own that is copied at entry.</summary>
internal sealed class FinallyArgumentsRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && body.ExceptionHandlers.Any(IsFinally))
                Rewrite(method, body);
    }

    private static void Rewrite(MethodDefinition method, CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        instructions.CalculateOffsets();

        HashSet<Parameter> touched = [];
        foreach (var handler in body.ExceptionHandlers)
        {
            if (!IsFinally(handler)) continue;
            if (handler.HandlerStart?.Offset is not { } from || handler.HandlerEnd?.Offset is not { } to) continue;

            foreach (var instruction in instructions)
                if (instruction.Offset >= from && instruction.Offset < to
                                               && instruction.Operand is Parameter argument
                                               && IsValueArgument(method, argument))
                    touched.Add(argument);
        }

        if (touched.Count == 0)
        {
            instructions.OptimizeMacros();

            return;
        }

        Dictionary<Parameter, CilLocalVariable> copies = [];
        foreach (var argument in touched.OrderBy(one => one.MethodSignatureIndex))
            copies[argument] = body.Declare(new CilLocalVariable(argument.ParameterType));

        foreach (var instruction in instructions)
        {
            if (instruction.Operand is not Parameter argument || !copies.TryGetValue(argument, out var copy)) continue;

            instruction.OpCode = instruction.OpCode.Code switch
            {
                CilCode.Ldarg => CilOpCodes.Ldloc,
                CilCode.Starg => CilOpCodes.Stloc,
                CilCode.Ldarga => CilOpCodes.Ldloca,
                _ => throw new InvalidOperationException(
                    $"'{method.FullName}' names an argument by {instruction.OpCode.Code} but that instruction reads "
                    + "none.")
            };
            instruction.Operand = copy;
        }

        var at = 0;
        foreach (var (argument, copy) in copies)
        {
            instructions.Insert(at++, new CilInstruction(CilOpCodes.Ldarg, argument));
            instructions.Insert(at++, new CilInstruction(CilOpCodes.Stloc, copy));
        }

        instructions.OptimizeMacros();
    }

    private static bool IsValueArgument(MethodDefinition method, Parameter argument)
    {
        if (argument.ParameterType is ByReferenceTypeSignature) return false;

        return !ReferenceEquals(argument, method.Parameters.ThisParameter)
               || method.DeclaringType is { IsValueType: false };
    }

    private static bool IsFinally(CilExceptionHandler handler)
    {
        return handler.HandlerType == CilExceptionHandlerType.Finally;
    }
}
