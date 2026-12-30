using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Select.Lowering;

// This module's own values are dissolved into cells. Framework types are not and their operations call the host.
internal sealed partial class LiftCore
{
    private static readonly HashSet<string> ArrayInterfaces = new(StringComparer.Ordinal)
    {
        "System.Array", "System.ICloneable", "System.Collections.IEnumerable", "System.Collections.ICollection",
        "System.Collections.IList", "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable", "System.Collections.Generic.IEnumerable`1",
        "System.Collections.Generic.ICollection`1", "System.Collections.Generic.IList`1",
        "System.Collections.Generic.IReadOnlyCollection`1", "System.Collections.Generic.IReadOnlyList`1"
    };

    private IReadOnlySet<string>? _dissolvedContracts;
    private IReadOnlyList<TypeSignature>? _dissolvedForms;

    /// <summary>Gets or sets by element type the routines that copy an array out to the host and back.</summary>
    internal IReadOnlyDictionary<string, (int Outward, int Inward)> ArrayMarshals { get; set; } =
        new Dictionary<string, (int Outward, int Inward)>();

    /// <summary>
    ///     Gets or sets by element type the routines that copy a host run into the engine and write it back.
    /// </summary>
    internal IReadOnlyDictionary<string, (int FromHost, int ToHost)> HostRunRoutines { get; set; } =
        new Dictionary<string, (int FromHost, int ToHost)>();

    internal CopiedArrayTypes CopiedArrays { get; set; } = CopiedArrayTypes.None;

    internal AllocatedArrays AllocatedArrays { get; set; } = AllocatedArrays.None;

    // Arrays returned by framework calls are copied in and any array the program stores is then one the engine can
    // read.
    private EClassId CopyReturnedArray(ExternalCallInfo info, EClassId returned)
    {
        if (ReferenceKinds.Of(returned) != ReferenceKind.Handle
            || info.Descriptor is not { } member
            || CopiedArrays.CopiedElementType(member) is not { } element
            || !HostRunRoutines.TryGetValue(element, out var routines))
            return returned;

        var copy = EmitCall(routines.FromHost, [returned, EmitConst(Value.I64(1))]);
        ReferenceKinds.Record(copy, ReferenceKind.Pointer);

        return copy;
    }

    internal bool CopiesToHost(TypeSignature declared)
    {
        // A routine copies only the outer cells. Inner arrays that the engine made would reach the host as engine
        // arrays.
        if (ArrayMarshalSynthesis.PassedArrayElement(declared) is SzArrayTypeSignature inner
            && AllocatedArrays.MayHold(inner.BaseType))
            return false;

        // A copy back of an array of sequences would replace the originals with copies. It is passed only where the
        // host just reads it.
        if (ArrayMarshalSynthesis.HoldsSequences(declared) && !ArrayMarshalSynthesis.IsReadOnlyListing(declared))
            return false;

        var element = ArrayMarshalSynthesis.ElementOf(declared) ?? ArrayMarshalSynthesis.SpanElementOf(declared);

        return element is not null
               && ArrayMarshals.ContainsKey(element)
               && !ArrayMarshalSynthesis.CopiesAsList(declared);
    }

    internal EClassId? EmitArrayOut(EClassId array, SzArrayTypeSignature type)
    {
        if (ArrayMarshalSynthesis.ElementOf(type) is not { } element
            || !ArrayMarshals.TryGetValue(element, out var routines))
            return null;

        var host = EmitCall(routines.Outward, [array, EmitConst(Value.I64(0))]);
        ReferenceKinds.Record(host, ReferenceKind.Handle);

        return host;
    }

    private EClassId[] CopyArraysToHost(
        ExternalCallInfo info, EClassId[] args, out List<(int Inward, EClassId Array, EClassId Host, EClassId IsHost)> copied)
    {
        copied = [];
        if (info.HostCall == HostCallKind.Level || ArrayMarshals.Count == 0) return args;
        if (info.Descriptor is not { Signature: { } signature } member) return args;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var first = info.IsInstanceMethod ? 1 : 0;
        EClassId[]? passed = null;

        // A listing interface's member reads its receiver as a run and a receiver this compile cannot place is copied
        // out too.
        List<(int Operand, TypeSignature Declared)> runs = [];
        if (info.IsInstanceMethod && member.DeclaringType is ITypeDefOrRef owner)
            runs.Add((0, owner.ToTypeSignature(false)));
        for (var i = 0; i < signature.ParameterTypes.Count; i++)
            runs.Add((first + i, signature.ParameterTypes[i].InstantiateGenericTypes(generics)));

        foreach (var (operand, declared) in runs)
        {
            if (operand >= args.Length) break;
            if (ReferenceKinds.Of(args[operand]) == ReferenceKind.Handle) continue;

            // A receiver that may be a dissolved object is left as it is for the boundary to pass as the program's own.
            var dissolvable = declared is not AsmResolver.DotNet.Signatures.SzArrayTypeSignature
                              && MayBeDissolved(declared)
                              && !HoldsNoProgramObject(info, args, operand);

            // A span is passed as the array the host builds it from and only a writable one is copied back.
            var span = operand >= first ? ArrayMarshalSynthesis.SpanElementOf(declared) : null;
            if ((ArrayMarshalSynthesis.ElementOf(declared) ?? span) is not { } element
                || !ArrayMarshals.TryGetValue(element, out var routines))
                continue;

            // An array of the program's own objects reaches the host as a list that no array parameter accepts.
            if (ArrayMarshalSynthesis.CopiesAsList(declared)) continue;

            var array = args[operand];
            var held = ReferenceKinds.Of(array) == ReferenceKind.Pointer
                ? EmitConst(Value.I64(0))
                : EmitIsHostObject(array);
            if (dissolvable) held = EmitBinary(ENodeOp.Or, held, EmitIsTagged(array, held));

            var host = EmitCall(routines.Outward, [array, held]);
            ReferenceKinds.Record(host, dissolvable ? ReferenceKind.Unknown : ReferenceKind.Handle);

            passed ??= [.. args];
            passed[operand] = host;

            // The host cannot change an array through a read-only view and there is nothing to copy back.
            if (!declared.IsReadOnlySpan() && !ArrayMarshalSynthesis.IsReadOnlyListing(declared))
                copied.Add((routines.Inward, array, host, held));
        }

        return passed ?? args;
    }

    // An object stores its type's tag where an array stores zero. A host object is read as the null reference.
    private EClassId EmitIsTagged(EClassId reference, EClassId isHost)
    {
        var instance = Graph.Add(
            new ENode(ENodeOp.Select, [isHost, EmitConst(Value.Ref(Boundary.NullHandle)), reference]));
        var tag = Graph.Add(new ENode(ENodeOp.Load, [instance, Effect], aux: Geometry.TagOffset));
        Effect = tag;

        return EmitIsNonZero(tag);
    }

    private void CopyArraysBack(List<(int Inward, EClassId Array, EClassId Host, EClassId IsHost)> copied)
    {
        foreach (var (inward, array, host, held) in copied) EmitCall(inward, [array, host, held]);
    }

    internal EClassId EmitFrameworkBox(int typeIndex, EClassId value)
    {
        var boxed = Graph.Add(new ENode(ENodeOp.Syscall,
            [EmitConst(Value.I64(typeIndex)), value, EmitConst(Value.I64((long)BoxOp.Make)), Effect],
            aux: Boundary.BoxFramework));
        Effect = boxed;

        // Recorded as a handle or a boxed framework value passed to an object parameter would be refused.
        ReferenceKinds.Record(boxed, ReferenceKind.Handle);
        return boxed;
    }

    internal EClassId EmitFrameworkUnbox(int typeIndex, EClassId boxed)
    {
        var read = Graph.Add(new ENode(ENodeOp.Syscall,
            [EmitConst(Value.I64(typeIndex)), boxed, EmitConst(Value.I64((long)BoxOp.Read)), Effect],
            aux: Boundary.BoxFramework));
        Effect = read;
        return read;
    }

    /// <summary>Lowers <c>isinst</c> of a delegate type by the number stored in a delegate this program made.</summary>
    internal EClassId EmitDelegateIsInst(int number, bool mixed, int? hostIndex, EClassId reference)
    {
        if (!mixed) return EmitOwnDelegateIsInst(number, reference, null);

        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        var held = EmitIsHostObject(reference);
        var hosts = hostIndex is { } index
            ? Graph.Add(new ENode(ENodeOp.Select, [EmitFrameworkTypeTest(index, reference), reference, nullRef]))
            : nullRef;

        return Graph.Add(new ENode(ENodeOp.Select, [held, hosts, EmitOwnDelegateIsInst(number, reference, held)]));
    }

    internal EClassId EmitDelegateCast(int number, bool mixed, int? hostIndex, EClassId reference)
    {
        if (DisableChecks) return reference;

        var matched = EmitIsNonZero(EmitDelegateIsInst(number, mixed, hostIndex, reference));
        var rejected = Graph.Add(new ENode(ENodeOp.And,
            [EmitIsNonZero(reference), Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), matched]))]));

        Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [rejected, Effect],
            aux: (int)SynthesizedFault.InvalidCast));

        return reference;
    }

    private EClassId EmitOwnDelegateIsInst(int number, EClassId reference, EClassId? held)
    {
        var nullRef = EmitConst(Value.Ref(Boundary.NullHandle));
        if (number == 0) return nullRef;

        // A host object reads as zero and the cell is read from an instance or from null.
        var instance = held is { } requested
            ? Graph.Add(new ENode(ENodeOp.Select, [requested, nullRef, reference]))
            : reference;
        var kept = EmitLoadField(instance, DelegateShape.TypeCell);
        var differs = EmitIsNonZero(Graph.Add(new ENode(ENodeOp.Sub, [kept, EmitConst(Value.I64(number))])));

        return Graph.Add(new ENode(ENodeOp.Select, [differs, nullRef, reference]));
    }

    internal EClassId EmitFrameworkTypeTest(int typeIndex, EClassId reference)
    {
        var result = Graph.Add(new ENode(ENodeOp.Syscall,
            [EmitConst(Value.I64(typeIndex)), reference, Effect],
            aux: Boundary.TypeTest));
        Effect = result;
        return result;
    }

    /// <summary>Gets the operands of a host call that need a holder.</summary>
    internal HostHolderOperands HostOperandsOf(
        IMethodDescriptor callee, EClassId[] args, IDictionary<EClassId, int> concreteTypes)
    {
        if (callee.Signature is not { } signature) return HostHolderOperands.None;

        // A constructor's operands include no receiver. The host call's identity counts them the same way.
        var first = signature.HasThis && callee.Name?.ToString() != ".ctor" ? 1 : 0;
        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(callee);
        Dictionary<int, int>? holders = null;

        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            var operand = first + i;
            if (operand >= args.Length) break;
            if (!MayBeDissolved(signature.ParameterTypes[i].InstantiateGenericTypes(generics))) continue;
            if (Accepts.UnprovenRefCanLeave && Accepts.HolderTypes.MayBeHostObject(signature.ParameterTypes[i])) continue;
            if (ReferenceKinds.Of(args[operand]) != ReferenceKind.Pointer) continue;
            if (!concreteTypes.TryGetValue(args[operand], out var typeId)) continue;

            holders ??= [];
            holders[i] = typeId;
        }

        return holders is null ? HostHolderOperands.None : new HostHolderOperands { ByPosition = holders };
    }

    private void RequireMarshallableReferences(ExternalCallInfo info, EClassId[] args, IReadOnlyList<bool>? told)
    {
        // A level runs in another image with the caller's cells at the same offsets and a reference names the same cell
        // there. The check below is for a host that would read our address as a table index.
        if (info.HostCall == HostCallKind.Level) return;

        if (ContainsEngineDelegate(info))
            throw new UnsupportedIlException(null,
                $"{info.Reference.DeclaringTypeFullName}::{info.Reference.MethodName} is a member of a framework type "
                + "holding a delegate this program makes. The host keeps the delegate as a copy it can call and this "
                + "machine cannot read it back.");

        bool IsDistinguished(int word)
        {
            return told is not null && word < told.Count && told[word];
        }

        // The host sees a program object as a stand-in that holds none of its fields.
        if (info.IsInstanceMethod && IsDistinguished(0)
                                  && info.Reference.DeclaringTypeFullName == "System.Object"
                                  && info.Reference.MethodName == "MemberwiseClone")
            throw new UnsupportedIlException(null,
                "System.Object::MemberwiseClone is called on an object this program makes. The host holds only a "
                + "stand-in for it and the copy would hold none of the object's fields.");

        var parameterNames = info.Reference.ParameterTypeNames;
        var firstParameter = info.IsInstanceMethod ? 1 : 0;

        if (info.IsInstanceMethod && args.Length > 0 && !IsDistinguished(0) && MayBeEngineReceiver(info)
            && ReferenceKinds.Of(args[0]) != ReferenceKind.Handle)
            throw new UnsupportedIlException(null,
                $"{info.Reference.DeclaringTypeFullName}::{info.Reference.MethodName} is called here on a receiver "
                + "this compile cannot prove is an object the host owns and not one this program dissolved. The two "
                + $"are the same number. The receiver is {DescriptionOf(args[0])}.");

        for (var i = 0; i < parameterNames.Count; i++)
        {
            // Only EmitHostArray passes a span as an array the host holds. The host cannot read the memory of any other
            // span.
            if (parameterNames[i].StartsWith("System.ReadOnlySpan`1", StringComparison.Ordinal)
                || parameterNames[i].StartsWith("System.Span`1", StringComparison.Ordinal))
            {
                var span = firstParameter + i;
                if (span < args.Length && ReferenceKinds.Of(args[span]) != ReferenceKind.Handle)
                    throw new UnsupportedIlException(null,
                        $"{info.Reference.DeclaringTypeFullName}::{info.Reference.MethodName} receives a span here in "
                        + $"position {i} that this compile did not build from elements. There is no array behind it "
                        + "for the boundary to rebuild it from.");

                continue;
            }

            var operand = firstParameter + i;
            var mayBeEngine = HoldsNoProgramObject(info, args, operand)
                ? MayBeEngineArray(info, i, parameterNames[i])
                : MayBeEngineAllocated(info, i, parameterNames[i]) || TakesDelegate(info, i);
            if (!mayBeEngine) continue;

            if (operand >= args.Length || IsDistinguished(operand)) continue;
            if (ReferenceKinds.Of(args[operand]) == ReferenceKind.Handle) continue;

            throw new UnsupportedIlException(null,
                $"{info.Reference.DeclaringTypeFullName}::{info.Reference.MethodName} receives an argument here in "
                + $"position {i} that this compile cannot prove is an object the host owns and not one this program "
                + $"dissolved. The two are the same number. The argument is {DescriptionOf(args[operand])} and its "
                + $"declared type '{OpenNameOf(parameterNames[i])}' is "
                + $"{(DissolvedContracts.Contains(OpenNameOf(parameterNames[i])) ? "" : "not ")}an interface a type "
                + "this compile lays out implements.");
        }
    }

    // These receivers may be either kind of reference. Generic listing receivers are copied out above unless no routine
    // copies the element.
    private bool MayBeEngineReceiver(ExternalCallInfo info)
    {
        var declaring = OpenNameOf(info.Reference.DeclaringTypeFullName);
        if (declaring is "System.Object" or "System.ValueType" or "System.Array"
            || (ArrayInterfaces.Contains(declaring) && !declaring.Contains('`')))
            return true;

        // A receiver of one instantiation is the engine's only where a dissolved type implements one that can represent
        // it.
        if (info.Descriptor?.DeclaringType is not TypeSpecification
            {
                Signature: GenericInstanceTypeSignature constructed
            })
            return DissolvedContracts.Contains(declaring);

        return MayBeDissolved(constructed)
               || (ArrayMarshalSynthesis.IsListing(constructed)
                   && ArrayMarshalSynthesis.ElementOf(constructed) is null
                   && AllocatedArrays.MayBeListed(constructed.TypeArguments[0]));
    }

    private bool ContainsEngineDelegate(ExternalCallInfo info)
    {
        return Module is { } module
               && info.Descriptor is { DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature holder } }
               && !PassedDelegates.IsDelegate(holder)
               && holder.TypeArguments.Any(argument => IsEngineDelegate(module, argument));
    }

    private static bool IsEngineDelegate(ModuleDefinition module, TypeSignature type)
    {
        return type switch
        {
            GenericInstanceTypeSignature generic => (PassedDelegates.IsDelegate(generic)
                                                     && PassedDelegates.IsConstructedBy(module, generic))
                                                    || generic.TypeArguments.Any(argument => IsEngineDelegate(module, argument)),
            SzArrayTypeSignature array => IsEngineDelegate(module, array.BaseType),
            _ => PassedDelegates.IsDelegate(type) && PassedDelegates.IsConstructedBy(module, type)
        };
    }

    private string DescriptionOf(EClassId value)
    {
        var kind = ReferenceKinds.Of(value);

        return Graph.Classes().TryGetValue(Graph.Find(value), out var nodes) && nodes.Count > 0
            ? $"{kind} defined by {string.Join(" or ", nodes.Select(node => node.Op.ToString()).Distinct())}"
            : $"{kind} with no defining node";
    }

    private bool CanBeVmAllocated(string parameterTypeName)
    {
        return parameterTypeName is "System.Object"
               || parameterTypeName.EndsWith("[]", StringComparison.Ordinal)
               || ArrayInterfaces.Contains(OpenNameOf(parameterTypeName))
               || DissolvedContracts.Contains(OpenNameOf(parameterTypeName));
    }

    // A collection parameter may receive an engine array only where the program makes arrays whose element could be the
    // collection's.
    private bool MayBeEngineAllocated(ExternalCallInfo info, int parameter, string parameterTypeName)
    {
        if (!CanBeVmAllocated(parameterTypeName)) return false;
        if (parameterTypeName is "System.Object") return true;
        if (DeclaredParameter(info, parameter) is { } declared
                ? MayBeDissolved(declared)
                : DissolvedContracts.Contains(OpenNameOf(parameterTypeName)))
            return true;

        return MayBeEngineArray(info, parameter, parameterTypeName);
    }

    // An engine array satisfies only an array type, object or an interface arrays implement. IValueTaskSource<bool> is
    // not one.
    private bool MayBeEngineArray(ExternalCallInfo info, int parameter, string parameterTypeName)
    {
        if (!CanBeVmAllocated(parameterTypeName)) return false;
        if (parameterTypeName is not "System.Object"
            && !parameterTypeName.EndsWith("[]", StringComparison.Ordinal)
            && !ArrayInterfaces.Contains(OpenNameOf(parameterTypeName)))
            return false;

        return AllocatedArrays.MayHold(DeclaredElement(info, parameter));
    }

    // Operand positions no longer match once a lowering has expanded the operands.
    private static bool HoldsNoProgramObject(ExternalCallInfo info, EClassId[] args, int operand)
    {
        return args.Length == info.ArgCount && info.WithoutProgramObjects.Contains(operand);
    }

    private static TypeSignature? DeclaredElement(ExternalCallInfo info, int parameter)
    {
        return DeclaredParameter(info, parameter) switch
        {
            SzArrayTypeSignature array => array.BaseType,
            GenericInstanceTypeSignature { TypeArguments: [var element] } => element,
            _ => null
        };
    }

    // The type of a parameter after the generic arguments of its owner and method are applied.
    private static TypeSignature? DeclaredParameter(ExternalCallInfo info, int parameter)
    {
        return info.Descriptor is { Signature: { } signature } member && parameter < signature.ParameterTypes.Count
            ? signature.ParameterTypes[parameter].InstantiateGenericTypes(GenericContext.FromMethod(member))
            : null;
    }

    private bool TakesDelegate(ExternalCallInfo info, int parameter)
    {
        return Module is { } module
               && info.Descriptor?.Signature is { } signature
               && parameter < signature.ParameterTypes.Count
               && PassedDelegates.IsDelegate(signature.ParameterTypes[parameter])
               && PassedDelegates.IsConstructedBy(module, signature.ParameterTypes[parameter]);
    }

    private IReadOnlyList<bool>? GetSiteDistinguished(ExternalCallInfo info, EClassId[] args)
    {
        if (!Accepts.UnprovenRefCanLeave || info.HostCall == HostCallKind.Level) return null;
        if (info.Descriptor is not { } member || HostCallee.GetLocatable(member, Accepts.HolderTypes)?.Words is not { } stated)
            return null;

        var told = new bool[stated.Count];
        var any = false;
        for (var word = 0; word < stated.Count && word < args.Length; word++)
        {
            if (!stated[word]) continue;

            var kind = ReferenceKinds.Of(args[word]);
            if (kind == ReferenceKind.Handle || (kind == ReferenceKind.Pointer && Accepts.HolderTypes.IsEmpty)) continue;

            told[word] = true;
            any = true;
        }

        return any ? told : null;
    }

    private void RaiseWhereDistinguished(IReadOnlyList<bool> told, EClassId[] args)
    {
        for (var word = 0; word < told.Count && word < args.Length; word++)
        {
            if (!told[word]) continue;

            Effect = Graph.Add(new ENode(ENodeOp.RaiseIf, [EmitOwnObject(args[word]), Effect],
                aux: (int)SynthesizedFault.InvalidCast));
        }
    }

    internal EClassId EmitOwnObject(EClassId reference)
    {
        var unheld = Graph.Add(new ENode(ENodeOp.Sub, [EmitConst(Value.I64(1)), EmitIsHostObject(reference)]));

        return Graph.Add(new ENode(ENodeOp.And, [EmitIsNonZero(reference), unheld]));
    }

    private static string DistinguishedSignatureOf(IReadOnlyList<bool> told)
    {
        List<string> positions = [];
        for (var at = 0; at < told.Count; at++)
            if (told[at])
                positions.Add(at.ToString(System.Globalization.CultureInfo.InvariantCulture));

        return string.Join(ExternalMethodRef.ParameterSeparator, positions);
    }

    private bool ResultIsDistinguished(ExternalCallInfo info)
    {
        return Accepts.UnprovenRefCanLeave && info.Descriptor is { } member
                                                      && !HostDelegatesRewrite.IsHostDelegateEntry(member)
                                                      && HostCallee.GetLocatable(member, Accepts.HolderTypes) is
                                                          { ReturnsHostObject: true };
    }

    private ReferenceKind GetResultKind(ExternalCallInfo info)
    {
        return info.Descriptor?.Signature?.ReturnType is { } returned
               && CanBeVmAllocated(OpenNameOf(returned.FullName))
            ? ReferenceKind.Pointer
            : ReferenceKind.Unknown;
    }

    /// <summary>
    ///     Gets the open names of the interfaces and framework base classes of the types this compile dissolves.
    /// </summary>
    internal IReadOnlySet<string> DissolvedContracts => _dissolvedContracts ??=
        new HashSet<string>(DissolvedSupertypes().Select(form => OpenNameOf(form.FullName)), StringComparer.Ordinal);

    private IReadOnlyList<TypeSignature> DissolvedForms => _dissolvedForms ??= [.. DissolvedSupertypes()];

    /// <summary>
    ///     Determines whether a value of a framework interface type may be an object of a dissolved type.
    /// </summary>
    internal bool MayBeDissolved(TypeSignature declared)
    {
        if (!DissolvedContracts.Contains(OpenNameOf(declared.FullName))) return false;

        return declared is not GenericInstanceTypeSignature wanted
               || DissolvedForms.OfType<GenericInstanceTypeSignature>().Any(form => Variance.MayStandFor(form, wanted));
    }

    // A framework class with state that a dissolved type derives from counts too. Its base classes count as well.
    private IEnumerable<TypeSignature> DissolvedSupertypes()
    {
        if (ObjectShapes is not { } shapes) yield break;

        foreach (var declared in shapes.Keys)
            for (var level = declared; level is not null; level = OwnBaseOf(level))
            {
                foreach (var implemented in level.Interfaces)
                    if (implemented.Interface is { } contract)
                        yield return contract.ToTypeSignature(false);

                if (level.BaseType is not { } framework || OwnBaseOf(level) is not null
                    || !FrameworkBaseState.HoldsState(framework))
                    continue;

                foreach (var supertype in FrameworkSupertypes(framework.ToTypeSignature(false)))
                    yield return supertype;
            }
    }

    // The class, its base classes below Object and all their interfaces. Each is given as this instantiation states it.
    private static IEnumerable<TypeSignature> FrameworkSupertypes(TypeSignature framework)
    {
        for (TypeSignature? level = framework; level is not null;)
        {
            var declared = level.ToTypeDefOrRef()?.ResolveDefinition();
            if (declared?.IsTypeOf("System", "Object") == true) yield break;

            yield return level;
            if (declared is null) yield break;

            var context = level is GenericInstanceTypeSignature generic
                ? GenericContext.FromType(generic)
                : default;
            foreach (var implemented in declared.Interfaces)
                if (implemented.Interface is { } contract)
                    yield return contract.ToTypeSignature(false).InstantiateGenericTypes(context);

            level = declared.BaseType?.ToTypeSignature(false).InstantiateGenericTypes(context);
        }
    }

    // A framework base is read as the class states it because its definition's interfaces use its own generic
    // parameters.
    private static TypeDefinition? OwnBaseOf(TypeDefinition type)
    {
        return type.BaseType?.ResolveDefinition() is { } declared
               && ReferenceEquals(declared.DeclaringModule, type.DeclaringModule)
            ? declared
            : null;
    }

    internal static string OpenNameOf(string name)
    {
        var open = name.IndexOf('<', StringComparison.Ordinal);

        return open < 0 ? name : name[..open];
    }

    internal bool AreAllHandles(EClassId[] elements)
    {
        foreach (var element in elements)
            if (ReferenceKinds.Of(element) != ReferenceKind.Handle)
                return false;

        return true;
    }

    internal EClassId EmitHostArray(int typeIndex, EClassId[] elements)
    {
        EClassId[] operands =
        [
            EmitConst(Value.I64(typeIndex)),
            EmitConst(Value.I64(elements.Length)),
            .. elements,
            Effect
        ];

        var made = Graph.Add(new ENode(ENodeOp.Syscall, operands, aux: Boundary.MakeArray));
        Effect = made;
        ReferenceKinds.Record(made, ReferenceKind.Handle);
        return made;
    }
}
