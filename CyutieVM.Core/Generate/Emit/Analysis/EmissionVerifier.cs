using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

internal static partial class EmissionVerifier
{
    /// <summary>Throws if anything this build emitted is malformed.</summary>
    public static void Verify(EngineBuild build)
    {
        switch (build.Target)
        {
            case IlTarget host:
                VerifyHost(host);

                return;

            case MeaningTarget level:
                VerifyLevel(level);

                return;

            default:
                throw new EmissionException(
                    $"Nothing verifies what {build.Target.GetType().Name} emitted and a body it wrote would reach an "
                    + "artifact unread.");
        }
    }

    private static void VerifyHost(IlTarget target)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        foreach (var routine in target.Routines)
            if (target.Realises(routine).CilMethodBody is null)
                throw new EmissionException($"{routine} was declared and has no body.");

        foreach (var method in target.Declared.SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            body.Instructions.CalculateOffsets();
            try
            {
                VerifyTokens(method, body, module);
                VerifySlots(method, body);
                VerifyControl(method, body);
            }
            catch (EmissionException malformed) when (target.GetImplemented(method) is { } stands)
            {
                // Generated names are random and the message names what the body implements to identify the writer.
                throw new EmissionException($"{malformed.Message} The body implements '{stands}'.", malformed);
            }
        }
    }

    private static void VerifyLevel(MeaningTarget target)
    {
        foreach (var routine in target.Routines)
        {
            var program = target.Wrote(routine)
                ?? throw new EmissionException($"{routine} was declared and has no body.");

            program.AssertFormFree();
        }
    }

    private static void VerifyTokens(MethodDefinition method, CilMethodBody body, ModuleDefinition module)
    {
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is not IMemberDescriptor member) continue;
            if (member.ContextModule is null || member.ContextModule == module) continue;

            throw Malformed(
                method, instruction,
                $"names '{member.FullName}' but {module.Name} holds no token for it");
        }
    }

    private static void VerifySlots(MethodDefinition method, CilMethodBody body)
    {
        var locals = body.LocalVariables.Count;
        var arguments = method.Parameters.Count + (method.Signature?.HasThis == true ? 1 : 0);

        foreach (var instruction in body.Instructions)
        {
            var code = instruction.OpCode.Code;

            if (instruction.IsLdloc() || instruction.IsStloc() || code is CilCode.Ldloca or CilCode.Ldloca_S)
            {
                if (instruction.Operand is CilLocalVariable declared && !body.LocalVariables.Contains(declared))
                    throw Malformed(method, instruction, "names a local this body does not declare");

                var index = LocalIndex(method, instruction);
                if (index >= locals)
                    throw Malformed(method, instruction, $"names local {index} of {locals}");
            }

            if (instruction.IsLdarg() || instruction.IsStarg() || code is CilCode.Ldarga or CilCode.Ldarga_S)
            {
                var position = ArgumentIndex(method, instruction);
                if (position >= arguments)
                    throw Malformed(method, instruction, $"names argument {position} of {arguments}");
            }
        }
    }

    private static StackReading VerifyControl(MethodDefinition method, CilMethodBody body)
    {
        Balanced(method, body);

        var code = body.Instructions;
        var count = code.Count;
        var depths = new int[count];
        var places = new int[count];
        Array.Fill(depths, -1);

        // One arena per body. A state reached again has the same depth and is widened in place.
        var arena = new StackKind[count + 16];
        var used = 0;
        var state = new StackKind[24];
        Queue<int> pending = new();

        void Visit(int index, ReadOnlySpan<StackKind> stack, CilInstruction from)
        {
            if (index < 0 || index >= count)
                throw Malformed(method, from, "sends control outside this body");

            if (depths[index] >= 0)
            {
                // A handler whose try is never reached is exempt from the balance check.
                if (depths[index] != stack.Length)
                    throw Malformed(
                        method, code[index],
                        $"is reached holding {depths[index]} on the stack and again holding {stack.Length}");

                if (Widened(arena.AsSpan(places[index], stack.Length), stack)) pending.Enqueue(index);

                return;
            }

            if (used + stack.Length > arena.Length)
                Array.Resize(ref arena, Math.Max(arena.Length * 2, used + stack.Length));

            stack.CopyTo(arena.AsSpan(used));
            places[index] = used;
            depths[index] = stack.Length;
            used += stack.Length;
            pending.Enqueue(index);
        }

        if (count > 0) Visit(0, [], code[0]);

        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.FilterStart is { } filter)
                Visit(code.GetIndexByOffset(filter.Offset), [StackKind.Reference], code[0]);

            if (handler.HandlerStart is not { } start) continue;

            ReadOnlySpan<StackKind> carried = handler.HandlerType is CilExceptionHandlerType.Exception
                or CilExceptionHandlerType.Filter
                ? [StackKind.Reference]
                : [];

            Visit(code.GetIndexByOffset(start.Offset), carried, code[0]);
        }

        while (pending.Count > 0)
        {
            var index = pending.Dequeue();
            var instruction = code[index];
            if (state.Length < depths[index] + Headroom) state = new StackKind[depths[index] + Headroom];

            var depth = Taken(method, instruction, body, arena, places[index], depths[index], state);

            switch (instruction.OpCode.Code)
            {
                case CilCode.Ret:
                    if (method.Signature?.ReturnsValue == true && depths[index] > 0)
                        CheckReturn(method, instruction, arena[places[index] + depths[index] - 1]);

                    continue;

                case CilCode.Leave:
                case CilCode.Leave_S:
                    depth = 0;

                    break;
            }

            if (CilFlow.OnlyFallsThrough(instruction))
            {
                if (index + 1 < count) Visit(index + 1, state.AsSpan(0, depth), instruction);

                continue;
            }

            foreach (var next in CilFlow.Positions(code, index))
                Visit(next, state.AsSpan(0, depth), instruction);
        }

        var tops = new StackWidth[count];
        var belows = new StackWidth[count];
        for (var at = 0; at < count; at++)
        {
            var held = depths[at];
            tops[at] = held > 0 ? Width(arena[places[at] + held - 1]) : StackWidth.Other;
            belows[at] = held > 1 ? Width(arena[places[at] + held - 2]) : StackWidth.Other;
        }

        return new StackReading(depths, tops, belows);
    }

    private static void Balanced(MethodDefinition method, CilMethodBody body)
    {
        try
        {
            body.VerifyLabels(false);
            body.ComputeMaxStack(false);
        }
        catch (StackImbalanceException unbalanced)
        {
            throw new EmissionException(
                $"The body of '{method.Name}' has a stack that does not balance at IL_{unbalanced.Offset:X4}.",
                unbalanced);
        }
        catch (Exception broken) when (broken is not OutOfMemoryException)
        {
            throw new EmissionException($"The body of '{method.Name}' is malformed: {broken.Message}", broken);
        }
    }

    private static int LocalIndex(MethodDefinition method, CilInstruction instruction)
    {
        try
        {
            return instruction.GetLocalVariableIndex();
        }
        catch (ArgumentException)
        {
            throw Malformed(method, instruction, "has no local operand");
        }
    }

    private static int ArgumentIndex(MethodDefinition method, CilInstruction instruction)
    {
        try
        {
            return instruction.GetParameterIndex();
        }
        catch (ArgumentException)
        {
            throw Malformed(method, instruction, "has no argument operand");
        }
    }

    private static EmissionException Malformed(MethodDefinition method, CilInstruction instruction, string why)
    {
        return new EmissionException(
            $"The body of '{method.Name}' at IL_{instruction.Offset:X4} {why}.");
    }
}
