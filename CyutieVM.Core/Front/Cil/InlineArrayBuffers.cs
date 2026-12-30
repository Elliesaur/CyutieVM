using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Turns a stack buffer that C# builds to pass arguments as a span into an array.</summary>
internal sealed class InlineArrayBuffers
{
    private const string ElementRef = "InlineArrayElementRef";
    private const string AsReadOnlySpan = "InlineArrayAsReadOnlySpan";

    private readonly CilMethodBody _body;
    private readonly ModuleDefinition _module;
    private readonly StackProducers _stack;

    private InlineArrayBuffers(CilMethodBody body, ModuleDefinition module)
    {
        _body = body;
        _module = module;
        _stack = LiftedBody.Of(body).Stack;
    }

    public static void Run(ModuleDefinition module)
    {
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body
                && body.LocalVariables.Any(local => ShapeOf(local.VariableType) is not null))
                new InlineArrayBuffers(body, module).RewriteBuffers();
    }

    private void RewriteBuffers()
    {
        // Read every buffer before rewriting any because a rewrite changes the flow the reading describes.
        List<Buffer> buffers = [];
        foreach (var local in _body.LocalVariables)
            if (ShapeOf(local.VariableType) is { } shape && UsesOf(local, shape.Length) is { } uses)
                buffers.Add(new Buffer(local, shape.Element, shape.Length, uses, ParamsCalls(uses)));

        foreach (var buffer in buffers)
        {
            buffer.Local.VariableType = new SzArrayTypeSignature(buffer.Element);
            if (buffer.ParamsCalls is { } calls)
                BuildOnStack(buffer, calls);
            else
                BuildInLocal(buffer);
        }

        if (buffers.Count > 0) _body.Instructions.CalculateOffsets();
    }

    // The buffer's address may only be taken to clear it, reach one of its elements or make a span over all of it.
    private List<BufferUse>? UsesOf(CilLocalVariable local, int length)
    {
        List<BufferUse> uses = [];
        foreach (var instruction in _body.Instructions)
        {
            if (!(instruction.IsLdloc() || instruction.IsStloc() || IsLocalAddress(instruction))
                || instruction.GetLocalVariable(_body.LocalVariables) != local)
                continue;

            if (!IsLocalAddress(instruction)
                || _stack.Consumers(instruction) is not [{ Instruction: var use }]
                || UseOf(instruction, use, length) is not { } read)
                return null;

            uses.Add(read);
        }

        return uses.Count > 0 ? uses : null;
    }

    private BufferUse? UseOf(CilInstruction address, CilInstruction use, int length)
    {
        if (use.OpCode.Code == CilCode.Initobj) return new BufferUse(UseKind.Clear, address, use, null);
        if (use.OpCode.Code != CilCode.Call || use.Operand is not IMethodDescriptor { Name.Value: var name } helper
            || !ToolchainTypes.IsHelper(helper))
            return null;

        if (name == ElementRef)
        {
            var store = _stack.Consumers(use) is [{ Instruction: var consumer }] && IsStore(consumer) ? consumer : null;

            return new BufferUse(UseKind.Element, address, use, store);
        }

        // A span over the whole buffer equals the one an array of that length converts to.
        if (name == AsReadOnlySpan && _stack.Find(use, 0) is { } counted
                                   && counted.IsLdcI4() && counted.GetLdcI4Constant() == length)
            return new BufferUse(UseKind.Span, address, use, counted);

        return null;
    }

    // A params buffer of a framework member with an array overload becomes that array to pass the elements to the host.
    private List<ParamsCall>? ParamsCalls(List<BufferUse> uses)
    {
        var code = _body.Instructions;
        List<ParamsCall> calls = [];
        CilInstruction? previous = null;
        foreach (var use in uses)
        {
            // Each write must start where the previous one ended to leave nothing else on the stack above the array.
            var follows = previous is not null && code[code.IndexOf(use.Address) - 1] == previous;
            switch (use.Kind)
            {
                case UseKind.Clear when previous is null:
                    previous = use.Use;
                    break;

                case UseKind.Element when follows && use.Partner is not null && IsElementAddress(use):
                    previous = use.Partner;
                    break;

                case UseKind.Span when follows && ArrayOverload(use.Use) is { Depth: 0 } call
                                               && code.IndexOf(call.Call) == code.IndexOf(use.Use) + 1:
                    calls.Add(call);
                    previous = null;
                    break;

                default:
                    return null;
            }
        }

        return previous is null && calls.Count > 0 ? calls : null;
    }

    private void BuildOnStack(Buffer buffer, List<ParamsCall> calls)
    {
        var item = buffer.Element.ToTypeDefOrRef();
        var next = 0;
        foreach (var use in buffer.Uses)
        {
            switch (use.Kind)
            {
                case UseKind.Clear:
                    use.Address.Become(CilOpCodes.Ldc_I4, buffer.Length);
                    use.Use.Become(CilOpCodes.Newarr, item);
                    break;

                case UseKind.Element:
                    use.Address.Become(CilOpCodes.Dup, null);
                    use.Use.Become(CilOpCodes.Nop, null);
                    ElementStore(use.Partner!, buffer.Element, item);
                    break;

                case UseKind.Span:
                    use.Address.Become(CilOpCodes.Nop, null);
                    use.Partner!.Become(CilOpCodes.Nop, null);
                    use.Use.Become(CilOpCodes.Nop, null);
                    calls[next].Call.Operand = calls[next].Overload;
                    next++;
                    break;
            }
        }
    }

    private void BuildInLocal(Buffer buffer)
    {
        var code = _body.Instructions;
        var item = buffer.Element.ToTypeDefOrRef();
        foreach (var use in buffer.Uses)
        {
            switch (use.Kind)
            {
                case UseKind.Clear:
                    use.Address.Become(CilOpCodes.Ldc_I4, buffer.Length);
                    use.Use.Become(CilOpCodes.Newarr, item);
                    code.Insert(code.IndexOf(use.Use) + 1, new CilInstruction(CilOpCodes.Stloc, buffer.Local));
                    break;

                case UseKind.Element:
                    use.Address.Become(CilOpCodes.Ldloc, buffer.Local);
                    use.Use.Become(CilOpCodes.Ldelema, item);
                    break;

                case UseKind.Span:
                    use.Address.Become(CilOpCodes.Ldloc, buffer.Local);
                    use.Partner!.Become(CilOpCodes.Nop, null);
                    use.Use.Operand = FromArray(buffer.Element);
                    break;
            }
        }
    }

    // A generic parameter may be a value type and is stored by its type.
    private static void ElementStore(CilInstruction store, TypeSignature element, ITypeDefOrRef item)
    {
        if (element.IsValueType || element is GenericParameterSignature)
            store.Become(CilOpCodes.Stelem, item);
        else
            store.Become(CilOpCodes.Stelem_Ref, null);
    }

    private ParamsCall? ArrayOverload(CilInstruction span)
    {
        if (_stack.Consumers(span) is not [var (call, depth)]
            || call is not { OpCode.Code: CilCode.Call or CilCode.Callvirt }
            || call.Operand is not MemberReference { Signature: MethodSignature signature } callee
            || OwnDefinitions.FindMethod(callee) is not null
            || depth >= signature.ParameterTypes.Count)
            return null;

        var at = signature.ParameterTypes.Count - 1 - depth;
        if (signature.ParameterTypes[at] is not GenericInstanceTypeSignature { TypeArguments: [var item] } spanned
            || !spanned.IsReadOnlySpan())
            return null;

        TypeSignature[] wanted =
        [
            .. signature.ParameterTypes.Select((parameter, place) =>
                place == at ? new SzArrayTypeSignature(item) : parameter)
        ];

        return FrameworkOverload.Find(_module, callee, signature, wanted) is { } overload
            ? new ParamsCall(call, overload, depth)
            : null;
    }

    private MemberReference FromArray(TypeSignature element)
    {
        var readOnly = new TypeReference(_module, _module.CorLibTypeFactory.CorLibScope, "System", "ReadOnlySpan`1");
        var item = new GenericParameterSignature(GenericParameterType.Type, 0);

        return new MemberReference(
            new TypeSpecification(new GenericInstanceTypeSignature(readOnly, true, [element])), "op_Implicit",
            MethodSignature.CreateStatic(
                new GenericInstanceTypeSignature(readOnly, true, [item]), [new SzArrayTypeSignature(item)]));
    }

    // Only matches the buffer address, a constant index and the call with nothing between them.
    private bool IsElementAddress(BufferUse use)
    {
        var code = _body.Instructions;
        var at = code.IndexOf(use.Use);

        return at >= 2 && code[at - 2] == use.Address && code[at - 1].IsLdcI4();
    }

    private static bool IsLocalAddress(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S;
    }

    private static bool IsStore(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Stobj or CilCode.Stind_Ref or CilCode.Stind_I or CilCode.Stind_I1
            or CilCode.Stind_I2 or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8;
    }

    // The length of an inline array is read from its name. It is the framework's type or one the compiler wrote into
    // the module.
    private static (TypeSignature Element, int Length)? ShapeOf(TypeSignature type)
    {
        if (type is not GenericInstanceTypeSignature { TypeArguments: [var element] } generic
            || generic.GenericType.Name?.ToString() is not { } name)
            return null;

        var tick = name.IndexOf('`');
        var prefix = generic.GenericType.Namespace == "System.Runtime.CompilerServices"
            ? "InlineArray"
            : generic.GenericType is TypeDefinition { DeclaringType.Name.Value: "<PrivateImplementationDetails>" }
                ? "<>y__InlineArray"
                : null;
        if (prefix is null || !name.StartsWith(prefix, StringComparison.Ordinal) || tick <= prefix.Length) return null;

        var digits = name[prefix.Length..tick];

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length > 0
            ? (element, length)
            : null;
    }

    // Partner is the store of an element write or null when there is none. For a span it is the length.
    private sealed record BufferUse(UseKind Kind, CilInstruction Address, CilInstruction Use, CilInstruction? Partner);

    private sealed record ParamsCall(CilInstruction Call, MemberReference Overload, int Depth);

    private enum UseKind
    {
        Clear,
        Element,
        Span
    }

    private sealed record Buffer(
        CilLocalVariable Local, TypeSignature Element, int Length, List<BufferUse> Uses, List<ParamsCall>? ParamsCalls);
}
