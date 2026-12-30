using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Front.Generics;

// A module that owns its nullables uses the owned struct except where the framework passes one in or out. There the
// value is boxed and unboxed and only the non-framework half changes.
internal sealed partial class ConstructedTypeCloner
{
    private GenericInstanceTypeSignature KeptOver(GenericInstanceTypeSignature generic)
    {
        List<TypeSignature> arguments = [];
        var differs = false;
        foreach (var argument in generic.TypeArguments)
        {
            var mapped = FrameworkNullables.IsNullable(argument) ? argument : MapType(argument);
            differs |= !ReferenceEquals(mapped, argument);
            arguments.Add(mapped);
        }

        return differs
            ? new GenericInstanceTypeSignature(generic.GenericType, generic.IsValueType, [.. arguments])
            : generic;
    }

    // A framework generic method keeps the framework's nullable as type argument. The value is converted around the
    // call.
    private bool KeepsArgument(MethodSpecification specification, TypeSignature argument)
    {
        return _nullables && FrameworkNullables.IsNullable(argument)
                          && FrameworkNullables.IsCrossingMember(specification, _crossingTuples, _crossingDelegates);
    }

    // A program method is specialized over the framework's nullable. Its body keeps that type where the framework holds
    // it and uses the owned struct elsewhere.
    private List<TypeSignature> SpecializedArguments(
        GenericInstanceMethodSignature signature, List<TypeSignature> mapped, ClonedType? made)
    {
        if (!_nullables) return mapped;

        List<TypeSignature> arguments = [];
        for (var at = 0; at < signature.TypeArguments.Count; at++)
        {
            var argument = signature.TypeArguments[at];
            var concrete = made is null ? argument : argument.InstantiateGenericTypes(made.Context);
            arguments.Add(FrameworkNullables.IsNullable(concrete) ? concrete : mapped[at]);
        }

        return arguments;
    }

    private bool KeepsSignature(MethodDefinition method, TypeSignature type)
    {
        return _bound.Contains(method) && FrameworkNullables.IsNullable(type);
    }

    private void FrameNullables(MethodDefinition method, CilMethodBody body)
    {
        var code = body.Instructions;
        code.ExpandMacros();

        if (_bound.Contains(method)) FrameBoundBody(method, body);

        for (var at = 0; at < code.Count; at++)
        {
            if (_frameworkHalves.Contains(code[at])) continue;

            // A typeof keeps the framework's type because the framework reads it.
            if (FrameworkNullables.IsTypeName(code, at)
                && code[at].Operand is TypeSpecification { Signature: var named }
                && FrameworkNullables.IsNullable(named))
            {
                _frameworkHalves.Add(code[at]);
                continue;
            }

            if (FramedSignature(code[at]) is not { } signature) continue;

            at = FrameArguments(body, at, signature);
            if (code[at].OpCode.Code != CilCode.Newobj && FrameworkNullables.IsNullable(signature.ReturnType))
                at = FrameResult(code, at, signature.ReturnType);
        }

        code.OptimizeMacros();
    }

    private MethodSignature? FramedSignature(CilInstruction instruction)
    {
        if (FrameworkNullables.FramedSignature(instruction, _crossingTuples, _crossingDelegates) is { } framework)
            return framework;

        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: MethodDefinition target }
               && _bound.Contains(target) && target.Signature is { } bound
               && (FrameworkNullables.IsNullable(bound.ReturnType)
                   || bound.ParameterTypes.Any(FrameworkNullables.IsNullable))
            ? bound
            : null;
    }

    // Spills the operands from the first nullable argument up and boxes each nullable. The call instruction becomes the
    // first store to keep branches to it working. Returns the new index of the call.
    private int FrameArguments(CilMethodBody body, int at, MethodSignature signature)
    {
        var parameters = signature.ParameterTypes;
        var first = parameters.ToList().FindIndex(FrameworkNullables.IsNullable);
        if (first < 0) return at;

        var code = body.Instructions;
        var call = code[at];
        if (at > 0 && code[at - 1].OpCode.OpCodeType == CilOpCodeType.Prefix)
            throw new NotSupportedException(
                $"{_rewritten?.FullName} passes a nullable to a framework member through a prefixed call. The prefix "
                + "binds the call and leaves no place to box the argument.");

        List<CilLocalVariable> slots =
            [.. parameters.Skip(first).Select(parameter => body.Declare(new CilLocalVariable(parameter)))];
        var moved = new CilInstruction(call.OpCode, call.Operand);
        call.Become(CilOpCodes.Stloc, slots[^1]);

        List<CilInstruction> framed = [];
        for (var one = slots.Count - 2; one >= 0; one--) framed.Add(new CilInstruction(CilOpCodes.Stloc, slots[one]));
        for (var one = 0; one < slots.Count; one++)
        {
            framed.Add(new CilInstruction(CilOpCodes.Ldloc, slots[one]));
            if (FrameworkNullables.IsNullable(parameters[first + one]))
                framed.AddRange(Boxed(parameters[first + one], frameworkUnbox: true));
        }

        framed.Add(moved);
        code.InsertRange(at + 1, framed);

        return at + framed.Count;
    }

    // Returns the last index written.
    private int FrameResult(CilInstructionCollection code, int at, TypeSignature returned)
    {
        var framed = Boxed(returned, frameworkUnbox: false);
        code.InsertRange(at + 1, framed);

        return at + framed.Count;
    }

    private void FrameBoundBody(MethodDefinition method, CilMethodBody body)
    {
        var code = body.Instructions;
        List<CilInstruction> prologue = [];
        foreach (var parameter in method.Parameters)
        {
            if (!FrameworkNullables.IsNullable(parameter.ParameterType)) continue;

            var shadow = body.Declare(new CilLocalVariable(parameter.ParameterType));
            foreach (var instruction in code)
            {
                if (!ReferenceEquals(instruction.Operand, parameter)) continue;

                instruction.OpCode = instruction.OpCode.Code switch
                {
                    CilCode.Ldarg => CilOpCodes.Ldloc,
                    CilCode.Ldarga => CilOpCodes.Ldloca,
                    _ => CilOpCodes.Stloc
                };
                instruction.Operand = shadow;
            }

            prologue.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));
            prologue.AddRange(Unboxed(parameter.ParameterType));
            prologue.Add(new CilInstruction(CilOpCodes.Stloc, shadow));
        }

        code.InsertRange(0, prologue);

        if (method.Signature is not { ReturnType: var returned } || !FrameworkNullables.IsNullable(returned)) return;

        foreach (var ret in code.Where(instruction => instruction.OpCode.Code == CilCode.Ret).ToList())
        {
            var framed = Boxed(returned, frameworkUnbox: true);
            var first = framed[0];
            ret.Become(first.OpCode, first.Operand);
            framed[0] = ret;
            framed.Add(new CilInstruction(CilOpCodes.Ret));
            code.InsertRange(code.IndexOf(ret) + 1, framed.Skip(1));
        }
    }

    // The box is the framework side for a value coming in and the unbox for a value going out.
    private List<CilInstruction> Boxed(TypeSignature nullable, bool frameworkUnbox)
    {
        var type = nullable.ToTypeDefOrRef();
        var box = new CilInstruction(CilOpCodes.Box, type);
        var unbox = new CilInstruction(CilOpCodes.Unbox_Any, type);
        _frameworkHalves.Add(frameworkUnbox ? unbox : box);

        return [box, unbox];
    }

    private List<CilInstruction> Unboxed(TypeSignature nullable)
    {
        return Boxed(nullable, frameworkUnbox: false);
    }

    // A generic clone only refers to a nullable after substitution. A call in it that would need conversion is refused
    // here.
    private void RefuseUnframed(CilMethodBody body)
    {
        foreach (var instruction in body.Instructions)
            if (FrameworkNullables.FramedSignature(instruction, _crossingTuples, _crossingDelegates) is not null)
                throw new NotSupportedException(
                    $"{_rewritten?.FullName} is a generic type's member instantiated over a nullable and passes it to "
                    + "the framework but a clone has no box for it.");
    }
}
