using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Writes the calls of a reading to the runtime in the form the build chose for it.</summary>
internal sealed class CallForms
{
    private const string HandleOfType = nameof(RuntimeTypeHandle);

    private const string HandleOfMethod = nameof(RuntimeMethodHandle);

    private const string HandleOfField = nameof(RuntimeFieldHandle);

    private static readonly Type[] Delegates =
        [typeof(Func<>), typeof(Func<,>), typeof(Func<,,>), typeof(Func<,,,>), typeof(Func<,,,,>)];

    private readonly IlTarget _target;
    private readonly MethodCopies _copies;
    private readonly MethodDefinition? _ofType;
    private readonly MethodDefinition? _ofObject;

    /// <summary>
    ///     Initializes the forms of one engine. The finder methods are <c>null</c> when the build names every method.
    /// </summary>
    public CallForms(
        IlTarget target, MethodCopies copies, MethodDefinition? ofType, MethodDefinition? ofObject)
    {
        _target = target;
        _copies = copies;
        _ofType = ofType;
        _ofObject = ofObject;
    }

    public MethodDefinition Copy(MethodDefinition method, ReadingForm form)
    {
        return Copy(method, form.Hash, form.Calls);
    }

    /// <summary>
    ///     Rewrites every call that leaves the module. A call the form does not fit goes through an address.
    /// </summary>
    public void Rewrite(CilMethodBody body, IList<CilInstruction> il, ReadingForm form)
    {
        // An object is searched each time because the next one may be of another type. Such a search never goes in a
        // loop.
        var looped = Looped(il);
        Rewrite(body, il, form.Hash, form.Calls, FinderOf(form.Hash), call => !looped.Contains(call));
    }

    private MethodDefinition Copy(MethodDefinition method, HashForm hash, CallForm calls)
    {
        var copies = _copies.Copy(method, hash);
        var finder = FinderOf(hash);
        foreach (var copy in copies)
        {
            var body = copy.CilMethodBody!;
            body.Instructions.ExpandMacros();
            Rewrite(body, body.Instructions, hash, calls, finder, _ => false);
            body.Instructions.OptimizeMacros();
        }

        return copies[0];
    }

    // The finder is copied only for the first call that needs it. Its copy calls through addresses to keep it from
    // calling itself.
    private Func<bool, MethodDefinition> FinderOf(HashForm hash)
    {
        var ofType = new Lazy<MethodDefinition>(() => Copy(_ofType!, hash, CallForm.Pointer));
        var ofObject = new Lazy<MethodDefinition>(() => Copy(_ofObject!, hash, CallForm.Pointer));

        return hasObject => hasObject ? ofObject.Value : ofType.Value;
    }

    private void Rewrite(
        CilMethodBody body, IList<CilInstruction> il, HashForm hash, CallForm form,
        Func<bool, MethodDefinition> finder, Func<CilInstruction, bool> searchesObject)
    {
        if (form is CallForm.Direct) return;

        var module = body.Owner!.DeclaringModule!;
        for (var at = 0; at < il.Count; at++)
        {
            var call = il[at];
            var isVirtual = call.OpCode.Code is CilCode.Callvirt;
            if (!isVirtual && call.OpCode.Code is not CilCode.Call) continue;
            if (call.Operand is not MemberReference { Signature: MethodSignature signature } callee) continue;

            // The address of a struct method takes the struct boxed. A prefix belongs to the call instruction itself.
            if (signature.HasThis != isVirtual || (at > 0 && il[at - 1].OpCode.OpCodeType is CilOpCodeType.Prefix))
                continue;
            if (callee.DeclaringType is TypeSpecification) continue;

            var written = form switch
            {
                CallForm.Delegate when Fits(signature) => ByDelegate(module, body, callee, signature),
                CallForm.Found when _ofType is not null && Spelled(callee, signature)
                                                        && (!signature.HasThis || searchesObject(call)) =>
                    ByPointer(body, callee, signature, Found(module, callee, signature, hash, finder)),
                _ => ByPointer(body, callee, signature, Address(callee, signature))
            };

            // The first of them takes the place of the call to keep branches to it right.
            (call.OpCode, call.Operand) = (written[0].OpCode, written[0].Operand);
            foreach (var instruction in written.Skip(1)) il.Insert(++at, instruction);
        }
    }

    // A generic argument cannot be an address or a ref struct.
    private static bool Fits(MethodSignature signature)
    {
        return signature.ParameterTypes.Count < Delegates.Length
               && signature.ParameterTypes.Append(signature.ReturnType).All(type =>
                   type is CorLibTypeSignature { ElementType: not ElementType.Void }
                       or SzArrayTypeSignature or TypeDefOrRefSignature { IsValueType: false }
                       or TypeDefOrRefSignature { Name: HandleOfType or HandleOfMethod or HandleOfField });
    }

    // The finder compares the plain names of the parameters. An object may implement an interface under other names.
    private static bool Spelled(MemberReference callee, MethodSignature signature)
    {
        return callee.DeclaringType is { } type && type.TryResolve(callee.ContextModule!.RuntimeContext, out var found)
               && !found.IsInterface && signature.ParameterTypes.All(IsPlain);
    }

    private static bool IsPlain(TypeSignature type)
    {
        return type switch
        {
            CorLibTypeSignature or TypeDefOrRefSignature => true,
            TypeSpecificationSignature shaped => IsPlain(shaped.BaseType),
            _ => false
        };
    }

    private static List<CilInstruction> Address(IMethodDescriptor callee, MethodSignature signature)
    {
        return signature.HasThis
            ? [new CilInstruction(CilOpCodes.Dup), new CilInstruction(CilOpCodes.Ldvirtftn, callee)]
            : [new CilInstruction(CilOpCodes.Ldftn, callee)];
    }

    private static List<CilInstruction> ByPointer(
        CilMethodBody body, IMethodDescriptor callee, MethodSignature signature, List<CilInstruction> address)
    {
        var calls = new CilInstruction(CilOpCodes.Calli, new StandAloneSignature(signature));
        if (signature.ParameterTypes.Count == 0 || !signature.HasThis) return [.. address, calls];

        // The object lies under its arguments on the stack. They are moved to locals while the address is taken.
        var (saves, loads) = Spill(body, signature);
        var pointer = body.Declare(new CilLocalVariable(callee.ContextModule!.CorLibTypeFactory.IntPtr));

        return
        [
            .. saves, .. address, new CilInstruction(CilOpCodes.Stloc, pointer), .. loads,
            new CilInstruction(CilOpCodes.Ldloc, pointer), calls
        ];
    }

    private static List<CilInstruction> ByDelegate(
        ModuleDefinition module, CilMethodBody body, IMethodDescriptor callee, MethodSignature signature)
    {
        var words = module.CorLibTypeFactory;
        TypeSignature[] types = [.. signature.ParameterTypes, signature.ReturnType];
        var type = module.DefaultImporter.ImportType(Delegates[signature.ParameterTypes.Count])
            .MakeGenericInstanceType(false, types).ToTypeDefOrRef();
        var makes = type.CreateMemberReference(
            ".ctor", MethodSignature.CreateInstance(words.Void, [words.Object, words.IntPtr]));
        var invokes = type.CreateMemberReference("Invoke", MethodSignature.CreateInstance(
            new GenericParameterSignature(GenericParameterType.Type, types.Length - 1),
            Enumerable.Range(0, types.Length - 1)
                .Select(at => (TypeSignature)new GenericParameterSignature(GenericParameterType.Type, at))));
        var (saves, loads) = Spill(body, signature);

        return
        [
            .. saves,
            .. signature.HasThis ? Array.Empty<CilInstruction>() : [new CilInstruction(CilOpCodes.Ldnull)],
            .. Address(callee, signature),
            new CilInstruction(CilOpCodes.Newobj, makes),
            .. loads,
            new CilInstruction(CilOpCodes.Callvirt, invokes)
        ];
    }

    private List<CilInstruction> Found(
        ModuleDefinition module, MemberReference callee, MethodSignature signature, HashForm hash,
        Func<bool, MethodDefinition> finder)
    {
        var takes = signature.ParameterTypes.Aggregate(0UL, (mixed, type) => Mix(hash, mixed, type.Name!));
        List<CilInstruction> finds =
        [
            signature.HasThis
                ? new CilInstruction(CilOpCodes.Dup)
                : new CilInstruction(CilOpCodes.Ldtoken, module.DefaultImporter.ImportType(callee.DeclaringType!)),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Mix(hash, 0, callee.Name!))),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)takes)),
            new CilInstruction(CilOpCodes.Call, finder(signature.HasThis))
        ];
        if (signature.HasThis) return finds;

        // A search goes through every method of a type. A static method is searched for only once.
        var known = ReadingFields.Address(_target);
        var found = new CilInstruction(CilOpCodes.Nop);

        return
        [
            new CilInstruction(CilOpCodes.Ldsfld, known),
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(found)),
            new CilInstruction(CilOpCodes.Pop),
            .. finds,
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Stsfld, known),
            found
        ];
    }

    private static HashSet<CilInstruction> Looped(IList<CilInstruction> il)
    {
        Dictionary<CilInstruction, int> places = new(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < il.Count; at++) places[il[at]] = at;

        HashSet<CilInstruction> looped = new(ReferenceEqualityComparer.Instance);
        for (var at = 0; at < il.Count; at++)
            if (il[at].Operand is CilInstructionLabel { Instruction: { } to } && places.TryGetValue(to, out var start))
                for (var inside = start; inside <= at; inside++)
                    looped.Add(il[inside]);

        return looped;
    }

    private static ulong Mix(HashForm form, ulong hash, string text)
    {
        return text.Aggregate(hash, (mixed, one) => form.Of(mixed, one));
    }

    private static (List<CilInstruction> Saves, List<CilInstruction> Loads) Spill(
        CilMethodBody body, MethodSignature signature)
    {
        var held = signature.ParameterTypes.Select(type => body.Declare(new CilLocalVariable(type))).ToList();

        return ([.. held.AsEnumerable().Reverse().Select(local => new CilInstruction(CilOpCodes.Stloc, local))],
            [.. held.Select(local => new CilInstruction(CilOpCodes.Ldloc, local))]);
    }
}
