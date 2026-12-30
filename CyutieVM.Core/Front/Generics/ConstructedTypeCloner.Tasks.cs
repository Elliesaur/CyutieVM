using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Generics;

// A task result that is a program struct or engine array is wrapped in a holder class. The host keeps the holder and
// the value stays in the engine.
internal sealed partial class ConstructedTypeCloner
{
    private const string TaskResultKey = "CyutieVM.OwnedTaskResult";
    private const string TaskResultsKey = "CyutieVM.OwnedTaskResults";
    private const string WhenAllName = "WhenAll";

    private static readonly HashSet<string> TaskTypes =
    [
        "System.Threading.Tasks.Task`1",
        "System.Threading.Tasks.ValueTask`1",
        "System.Threading.Tasks.TaskCompletionSource`1",
        "System.Runtime.CompilerServices.TaskAwaiter`1",
        "System.Runtime.CompilerServices.ValueTaskAwaiter`1",
        "System.Runtime.CompilerServices.AsyncTaskMethodBuilder`1",
        "System.Runtime.CompilerServices.AsyncValueTaskMethodBuilder`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1/ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1/ConfiguredValueTaskAwaiter"
    ];

    private static readonly GenericParameterSignature TypeResult = new(GenericParameterType.Type, 0);
    private static readonly GenericParameterSignature MethodResult = new(GenericParameterType.Method, 0);

    private enum ResultUse
    {
        None,
        Whole,
        Carried,
        Other
    }

    private static bool IsTaskType(GenericInstanceTypeSignature type)
    {
        return type.GenericType is TypeReference reference && TaskTypes.Contains(FrameworkName(reference));
    }

    private static bool IsTaskStatics(ITypeDescriptor? type)
    {
        return type?.FullName is "System.Threading.Tasks.Task" or "System.Threading.Tasks.ValueTask";
    }

    // The host can neither hold nor copy these values.
    private bool NeedsHolder(TypeSignature result)
    {
        return _elements.IsStruct(result) || (result is SzArrayTypeSignature { BaseType: var element }
                                              && _elements.Places(element, ElementRole.ArrayMembers));
    }

    private ClonedType? HolderOf(TypeSignature result)
    {
        if (_templateClones.Count == 0) CloneTemplates();

        var open = _templateClones[TaskResultKey];

        return Instance(new GenericInstanceTypeSignature(open, false, [result]), open);
    }

    private ClonedType? HeldResult(TypeSignature result, ClonedType? made)
    {
        var mapped = Mapped(result, made);

        return NeedsHolder(mapped) ? HolderOf(mapped) : null;
    }

    private TypeSignature? HeldTask(GenericInstanceTypeSignature task)
    {
        if (!IsTaskType(task) || task.TypeArguments is not [var result] || !NeedsHolder(result)
            || HolderOf(result) is not { } holder)
            return null;

        return new GenericInstanceTypeSignature(task.GenericType, task.IsValueType,
            [holder.Clone.ToTypeSignature(false)]);
    }

    private bool HoldResult(CilMethodBody body, ref int at, ClonedType? made)
    {
        var call = body.Instructions[at];
        if (call.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)) return false;

        MemberReference member;
        IList<TypeSignature> arguments = [];
        switch (call.Operand)
        {
            case MethodSpecification { Method: MemberReference method, Signature: { } instance }:
                member = method;
                arguments = instance.TypeArguments;
                break;

            case MemberReference method:
                member = method;
                break;

            default:
                return false;
        }

        if (member.Signature is not MethodSignature signature) return false;

        if (member.Parent is TypeSpecification { Signature: GenericInstanceTypeSignature owner } && IsTaskType(owner)
            && HeldResult(owner.TypeArguments[0], made) is { } held)
            return Hold(body, ref at, member, signature, TypeResult, held, Rebound(call.Operand, made)!);

        if (arguments.Count != 1 || !IsTaskStatics(member.DeclaringType)) return false;

        var argument = Mapped(arguments[0], made);
        if (member.Name == WhenAllName)
        {
            if (!NeedsHolder(new SzArrayTypeSignature(argument))) return false;

            call.Operand = WhenAll(body, member, signature, argument);

            return true;
        }

        if (!NeedsHolder(argument) || HolderOf(argument) is not { } result) return false;

        var holder = new GenericInstanceMethodSignature([result.Clone.ToTypeSignature(false)]);

        return Hold(body, ref at, member, signature, MethodResult, result, new MethodSpecification(member, holder));
    }

    // The result is the last argument. The holder is constructed where the call was and the call follows it.
    private bool Hold(CilMethodBody body, ref int at, MemberReference member, MethodSignature declared,
        GenericParameterSignature result, ClonedType holder, object operand)
    {
        var parameters = declared.ParameterTypes;
        for (var index = 0; index < parameters.Count; index++)
        {
            var use = UseOf(parameters[index], result);
            if (use == ResultUse.Other || (use == ResultUse.Whole && index != parameters.Count - 1))
                throw Unheld(body, member);
        }

        var returned = UseOf(declared.ReturnType, result);
        if (returned == ResultUse.Other) throw Unheld(body, member);

        var call = body.Instructions[at];
        if (parameters.Count > 0 && UseOf(parameters[^1], result) == ResultUse.Whole)
        {
            var opCode = call.OpCode;
            call.Become(CilOpCodes.Newobj, holder.Clone.Methods.First(method => method is
            {
                IsConstructor: true, IsStatic: false
            }));
            body.Instructions.Insert(++at, new CilInstruction(opCode, operand));
        }
        else
        {
            call.Operand = operand;
        }

        if (returned == ResultUse.Whole)
            body.Instructions.Insert(++at, new CilInstruction(CilOpCodes.Ldfld, holder.Clone.Fields.First(
                field => field.Name == nameof(CustomTaskResult<int>.Value))));

        return true;
    }

    // Builds an owned WhenAll that gathers the results in the engine. It takes an array or a sequence like the overload
    // the program called.
    private MethodDefinition WhenAll(CilMethodBody body, MemberReference member, MethodSignature declared,
        TypeSignature result)
    {
        var open = _templateClones[TaskResultsKey];
        var context = new GenericContext(null, new GenericInstanceMethodSignature([result]));
        List<TypeSignature> wanted =
        [
            .. declared.ParameterTypes.Select(parameter => MapType(Crossed(parameter.InstantiateGenericTypes(context))))
        ];

        return Instance(new GenericInstanceTypeSignature(open, false, [result]), open) is { } results
               && results.Clone.Methods.FirstOrDefault(method =>
                   method.Name == WhenAllName
                   && method.Signature is { } signature
                   && signature.ParameterTypes.Count == wanted.Count
                   && signature.ParameterTypes.Zip(wanted)
                       .All(pair => SignatureComparer.Default.Equals(pair.First, pair.Second))) is { } routine
            ? routine
            : throw Unheld(body, member);
    }

    // SpanCrossingRewrite has already turned span arguments into arrays.
    private static TypeSignature Crossed(TypeSignature parameter)
    {
        return parameter is GenericInstanceTypeSignature { TypeArguments: [var element] } span
               && (span.IsSpan() || span.IsReadOnlySpan())
            ? new SzArrayTypeSignature(element)
            : parameter;
    }

    private static ResultUse UseOf(TypeSignature type, GenericParameterSignature result)
    {
        switch (type)
        {
            case GenericParameterSignature parameter:
                return parameter.ParameterType == result.ParameterType && parameter.Index == result.Index
                    ? ResultUse.Whole
                    : ResultUse.None;

            case GenericInstanceTypeSignature generic:
                var uses = generic.TypeArguments.Select(argument => UseOf(argument, result)).ToList();
                if (uses.All(use => use == ResultUse.None)) return ResultUse.None;

                var blocked = IsTaskType(generic) ? ResultUse.Other : ResultUse.Whole;

                return uses.Any(use => use == ResultUse.Other || use == blocked) ? ResultUse.Other : ResultUse.Carried;

            case TypeSpecificationSignature wrapper:
                return UseOf(wrapper.BaseType, result) switch
                {
                    ResultUse.None => ResultUse.None,
                    ResultUse.Carried => ResultUse.Carried,
                    _ => ResultUse.Other
                };

            default:
                return ResultUse.None;
        }
    }

    private static NotSupportedException Unheld(CilMethodBody body, MemberReference member)
    {
        return new NotSupportedException(
            $"{body.Owner?.FullName} calls {member.FullName}. It takes or returns a struct this program declares or an "
            + "array the engine owns as a task's result in a form other than the result itself or another task over "
            + "it. The host would hold a value that lives in the engine.");
    }
}
