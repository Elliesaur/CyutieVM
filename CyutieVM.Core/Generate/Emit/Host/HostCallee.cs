using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Writes the callee of one host call as a call to the host member a program names.</summary>
internal static class HostCallee
{
    /// <summary>The suffix of a host call name that calls the member it names directly with no override.</summary>
    public const string Directly = " directly";

    private const string FakeFrameNamespace = "System.Runtime.CompilerServices";

    private const string FakeFrameName = "IAsyncStateMachine";

    private static readonly (string Namespace, string Name)[] ArrayContracts =
    [
        ("System", "Array"),
        ("System", "ICloneable"),
        ("System.Collections", "IEnumerable"),
        ("System.Collections", "ICollection"),
        ("System.Collections", "IList"),
        ("System.Collections", "IStructuralComparable"),
        ("System.Collections", "IStructuralEquatable"),
        ("System.Collections.Generic", "IEnumerable`1"),
        ("System.Collections.Generic", "ICollection`1"),
        ("System.Collections.Generic", "IList`1"),
        ("System.Collections.Generic", "IReadOnlyCollection`1"),
        ("System.Collections.Generic", "IReadOnlyList`1")
    ];

    public static bool ReturnsReference(IMethodDescriptor member)
    {
        return ReturnType(member) is { } resultType && IsHostObject(resultType);
    }

    /// <summary>Returns which of one host member's values refer to a host object. The receiver comes first.</summary>
    public static IReadOnlyList<bool>? HostObjectArguments(IMethodDescriptor member)
    {
        if (member.Signature is not { } signature) return null;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var constructs = string.Equals(member.Name, ".ctor", StringComparison.Ordinal);
        List<bool> carries = [];

        if (!constructs && signature.HasThis)
        {
            if (Declaring(member, generics) is not { } declaring) return null;

            carries.Add(IsHostObject(declaring));
        }

        foreach (var parameter in signature.ParameterTypes)
            carries.Add(IsHostObject(Valued(parameter.InstantiateGenericTypes(generics))));

        return carries;
    }

    /// <summary>
    /// Returns which values of one host member may be objects of the held types and whether its result may be.
    /// </summary>
    public static (IReadOnlyList<bool>? Words, bool ReturnsHostObject)? GetLocatable(
        IMethodDescriptor member, HostObjectTypes held)
    {
        if (member.Signature is not { } signature) return null;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var constructs = string.Equals(member.Name, ".ctor", StringComparison.Ordinal);
        List<bool> told = [];

        if (!constructs && signature.HasThis)
            told.Add(Declaring(member, generics) is { } declaring && held.MayBeHostObject(declaring));

        foreach (var parameter in signature.ParameterTypes)
            told.Add(held.MayBeHostObject(Valued(parameter.InstantiateGenericTypes(generics))));

        var result = !held.IsEmpty && ReturnType(member) is { } resultType && held.MayBeHostObject(resultType);

        return told.Contains(true) || result ? (told, result) : null;
    }

    /// <summary>Returns which value of one host call is a stand-in for an activation.</summary>
    public static int? ActivationArgument(IMethodDescriptor member)
    {
        return PassedMachine(member)?.At;
    }

    /// <summary>Returns the method that resumes a stand-in for the state machine passed to one member.</summary>
    public static MethodDefinition? ResumedBy(IMethodDescriptor member)
    {
        return PassedMachine(member) is { Machine: var machine } ? AsyncBuilderMarshal.ResumptionOf(machine) : null;
    }

    /// <summary>Writes one callee. Returns <c>null</c> on success or why it was refused.</summary>
    public static string? Wrote(
        ModuleDefinition module,
        MethodDefinition side,
        IMethodDescriptor member,
        CrossedShape shape,
        HostHandles handles,
        DissolvedObjects dissolved,
        bool directly = false)
    {
        member = ReplaceStateMachineArguments(module, member);
        if (member.Signature is not { } signature) return "the member declares no signature";

        if (ReferenceEquals(member, dissolved.HolderTypes.GetOrdinal))
        {
            var told = new CilMethodBody();
            told.Instructions.Add(CilOpCodes.Ldarg_0);
            told.Instructions.Add(CilOpCodes.Ret);
            side.CilMethodBody = told;

            return null;
        }

        if (ReferenceEquals(member, dissolved.HolderTypes.Binds)) return Binding(module, side, dissolved.HolderTypes, handles);

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var constructs = string.Equals(member.Name, ".ctor", StringComparison.Ordinal);
        var instance = !constructs && signature.HasThis;
        var declaring = Declaring(member, generics);
        if (declaring is null) return "the declaring type does not resolve";

        var resultType = ReturnType(member);
        if (resultType is null) return "the member returns a type nothing substituted";

        var takes = (instance ? 1 : 0) + signature.ParameterTypes.Count;
        if (shape.ReferenceArguments.Count != takes)
            return $"the member takes {takes} values where the host call passes {shape.ReferenceArguments.Count}";

        if (!ReturnsHost(resultType, shape.ReturnsHostObject, dissolved, out var returned))
            return shape.ReturnsHostObject
                ? $"the host call returns a host object and the member returns {resultType.FullName}"
                : $"the host call returns a number and the member returns {resultType.FullName}";

        List<PassedValue> words = [];
        if (instance)
        {
            if (!TryPass(declaring, shape.ReferenceArguments[0], true, dissolved, out var receiver))
                return $"a receiver of {declaring.FullName} is not passed by any word of this host call";

            words.Add(receiver);
        }

        for (var at = 0; at < signature.ParameterTypes.Count; at++)
        {
            var parameter = signature.ParameterTypes[at].InstantiateGenericTypes(generics);
            if (!TryPass(parameter, shape.ReferenceArguments[words.Count], false, dissolved, out var passed))
                return $"value {words.Count} of this host call does not pass a {parameter.FullName}";

            words.Add(passed);
        }

        var body = new CilMethodBody();
        body.InitializeLocals = true;
        var il = body.Instructions;
        var importer = module.DefaultImporter;

        for (var at = 0; at < words.Count; at++)
        {
            if (dissolved.HolderTypes.CallbackOf(words[at].Declared) is { } argument
                && HostObjectsRewrite.CallingBack(dissolved.HolderTypes, argument) is { } back)
            {
                CalledBack(il, importer, handles, words[at].Declared, side.Parameters[at], back);

                continue;
            }

            il.Add(CilOpCodes.Ldarg, side.Parameters[at]);
            Reads(il, body, importer, handles, words[at]);
        }

        CrossedTargets.Raise(member);
        il.Add(
            constructs
                ? CilOpCodes.Newobj
                : instance && !declaring.IsValueType && !directly
                    ? CilOpCodes.Callvirt
                    : CilOpCodes.Call,
            importer.ImportMethod(member));

        Writes(il, importer, handles, returned);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        side.CilMethodBody = body;

        return null;
    }

    private static string? Binding(ModuleDefinition module, MethodDefinition side, HostObjectTypes held, HostHandles handles)
    {
        if (handles.Binds is not { } binds) return "the build binds no holder because its table holds none";
        if (HostObjectsRewrite.FindFaultMaker(held) is not { } making)
            return "no member makes the holder of a fault";
        if (side.Parameters.Count != 4) return $"the host call takes {side.Parameters.Count} values where it binds four";

        var importer = module.DefaultImporter;
        var body = new CilMethodBody();
        body.InitializeLocals = true;
        var holder = new CilLocalVariable(module.CorLibTypeFactory.Object);
        body.LocalVariables.Add(holder);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg, side.Parameters[0]);
        il.Add(CilOpCodes.Ldarg, side.Parameters[2]);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Castclass, importer.ImportType(typeof(string)));
        il.Add(CilOpCodes.Ldarg, side.Parameters[3]);
        il.Add(CilOpCodes.Call, handles.Resolves);
        // The raise site's own code determines the type of the inner fault and it is read unchecked. A level above
        // could not test it because the faults its engine makes are its own objects.
        il.Add(CilOpCodes.Call, ReferenceAs.Of(module, importer.ImportTypeSignature(typeof(Exception))));
        il.Add(CilOpCodes.Call, making);
        il.Add(CilOpCodes.Stloc, holder);
        il.Add(CilOpCodes.Ldarg, side.Parameters[1]);
        il.Add(CilOpCodes.Ldloc, holder);
        il.Add(CilOpCodes.Call, binds);
        if (side.Signature?.ReturnType.IsVoid() != true)
        {
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Conv_I8);
        }

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        side.CilMethodBody = body;

        return null;
    }

    private static void CalledBack(
        CilInstructionCollection il,
        ReferenceImporter importer,
        HostHandles handles,
        TypeSignature declared,
        Parameter word,
        MethodDefinition thunk)
    {
        var type = importer.ImportType(declared.ToTypeDefOrRef());
        var held = new CilInstructionLabel();
        var done = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg, word);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bge, held);
        if (handles.Retains is { } keeps)
        {
            il.Add(CilOpCodes.Ldarg, word);
            il.Add(CilOpCodes.Neg);
            il.Add(CilOpCodes.Call, keeps);
        }

        il.Add(CilOpCodes.Ldarg, word);
        il.Add(CilOpCodes.Call, thunk);
        il.Add(CilOpCodes.Br, done);
        held.Instruction = il.Add(CilOpCodes.Ldarg, word);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Castclass, type);
        done.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static void Reads(
        CilInstructionCollection il,
        CilMethodBody body,
        ReferenceImporter importer,
        HostHandles handles,
        PassedValue passed)
    {
        if (!passed.IsHostObject)
        {
            Narrows(il, importer, passed.Element);
            if (passed.Reading is Reading.Addressed) Addresses(il, body, passed.Declared);

            return;
        }

        il.Add(CilOpCodes.Call, handles.Resolves);
        var type = importer.ImportType(passed.Declared.ToTypeDefOrRef());

        switch (passed.Reading)
        {
            // The value lives in a box the host holds. A member that writes through its receiver must get the address
            // of the box contents.
            case Reading.Addressed:
                il.Add(CilOpCodes.Call, handles.BoxOf(passed.Declared));
                il.Add(CilOpCodes.Unbox, type);

                return;
            case Reading.Copied:
                ReadOutsideBox(il, handles, passed.Declared, type);
                Addresses(il, body, passed.Declared);

                return;
            default:
                if (Spanned(passed.Declared) is { } spanned) ReadArray(il, importer, spanned, type);
                else if (passed.Declared.IsValueType) ReadOutsideBox(il, handles, passed.Declared, type);
                else if (passed.Declared is ArrayBaseTypeSignature || ImplementedByArrays(passed.Declared))
                    il.Add(CilOpCodes.Call, ReferenceAs.Of(importer.TargetModule, passed.Declared));
                else il.Add(CilOpCodes.Unbox_Any, type);

                return;
        }
    }

    private static bool ImplementedByArrays(TypeSignature declared)
    {
        if (FrameworkTypes.NamedType(declared) is not { } named) return false;

        foreach (var (space, name) in ArrayContracts)
            if (named.IsTypeOf(space, name))
                return true;

        return false;
    }

    private static TypeSignature? Spanned(TypeSignature declared)
    {
        return declared is GenericInstanceTypeSignature { TypeArguments: [var element] } instance
               && (instance.GenericType.IsTypeOf("System", "ReadOnlySpan`1")
                   || instance.GenericType.IsTypeOf("System", "Span`1"))
            ? element
            : null;
    }

    private static void ReadArray(
        CilInstructionCollection il, ReferenceImporter importer, TypeSignature element, ITypeDefOrRef span)
    {
        var corlib = importer.TargetModule.CorLibTypeFactory;
        var opened = new GenericParameterSignature(GenericParameterType.Type, 0);
        il.Add(CilOpCodes.Call, ReferenceAs.Of(importer.TargetModule, element.MakeSzArrayType()));
        il.Add(
            CilOpCodes.Newobj,
            new MemberReference(span, ".ctor", MethodSignature.CreateInstance(corlib.Void, [opened.MakeSzArrayType()])));
    }

    private static void ReadOutsideBox(
        CilInstructionCollection il, HostHandles handles, TypeSignature declared, ITypeDefOrRef type)
    {
        if (declared.IsValueType) il.Add(CilOpCodes.Call, handles.BoxOf(declared));
        il.Add(CilOpCodes.Unbox_Any, type);
    }

    private static void Addresses(
        CilInstructionCollection il, CilMethodBody body, TypeSignature declared)
    {
        var held = new CilLocalVariable(declared);
        body.LocalVariables.Add(held);
        il.Add(CilOpCodes.Stloc, held);
        il.Add(CilOpCodes.Ldloca, held);
    }

    private static void Narrows(
        CilInstructionCollection il, ReferenceImporter importer, ElementType element)
    {
        switch (element)
        {
            case ElementType.Boolean:
                il.Add(CilOpCodes.Ldc_I4_0);
                il.Add(CilOpCodes.Conv_I8);
                il.Add(CilOpCodes.Cgt_Un);
                return;
            case ElementType.Char:
                il.Add(CilOpCodes.Conv_U2);
                return;
            case ElementType.I1:
                il.Add(CilOpCodes.Conv_I1);
                return;
            case ElementType.U1:
                il.Add(CilOpCodes.Conv_U1);
                return;
            case ElementType.I2:
                il.Add(CilOpCodes.Conv_I2);
                return;
            case ElementType.U2:
                il.Add(CilOpCodes.Conv_U2);
                return;
            case ElementType.I4:
                il.Add(CilOpCodes.Conv_I4);
                return;
            case ElementType.U4:
                il.Add(CilOpCodes.Conv_U4);
                return;
            case ElementType.I:
                il.Add(CilOpCodes.Conv_I);
                return;
            case ElementType.U:
                il.Add(CilOpCodes.Conv_U);
                return;
            case ElementType.R4:
                il.Add(CilOpCodes.Call, Bits(importer, false));
                il.Add(CilOpCodes.Conv_R4);
                return;
            case ElementType.R8:
                il.Add(CilOpCodes.Call, Bits(importer, false));
                return;
            default:
                return;
        }
    }

    private static void Writes(
        CilInstructionCollection il,
        ReferenceImporter importer,
        HostHandles handles,
        Returned returned)
    {
        if (returned.IsHostObject)
        {
            // A value the host holds in a box is given the box. The number the engine reads back then refers to the
            // same storage the member returned.
            if (returned.Boxed is { } boxed)
                il.Add(CilOpCodes.Box, importer.ImportType(boxed.ToTypeDefOrRef()));

            il.Add(CilOpCodes.Call, handles.Interns);

            return;
        }

        switch (returned.Element)
        {
            case ElementType.Void:
                il.Add(CilOpCodes.Ldc_I4_0);
                il.Add(CilOpCodes.Conv_I8);
                return;
            case ElementType.U4:
            case ElementType.U:
                il.Add(CilOpCodes.Conv_U8);
                return;
            case ElementType.I8:
            case ElementType.U8:
                return;
            case ElementType.R4:
                il.Add(CilOpCodes.Conv_R8);
                il.Add(CilOpCodes.Call, Bits(importer, true));
                return;
            case ElementType.R8:
                il.Add(CilOpCodes.Call, Bits(importer, true));
                return;
            default:
                il.Add(CilOpCodes.Conv_I8);
                return;
        }
    }

    private static TypeSignature? ReturnType(IMethodDescriptor member)
    {
        if (member.Signature is not { } signature) return null;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var resultType = string.Equals(member.Name, ".ctor", StringComparison.Ordinal)
            ? Declaring(member, generics)
            : signature.ReturnType.InstantiateGenericTypes(generics);

        return resultType is GenericParameterSignature ? null : resultType;
    }

    private static TypeSignature? Declaring(
        IMethodDescriptor member, AsmResolver.DotNet.Signatures.GenericContext generics)
    {
        if (member.DeclaringType is not ITypeDefOrRef declaring) return null;

        if (declaring is TypeSpecification { Signature: { } constructed })
            return constructed.InstantiateGenericTypes(generics);

        return declaring.ToResolvedSignature();
    }

    private static (int At, TypeDefinition Machine)? PassedMachine(IMethodDescriptor member)
    {
        if (member.Signature is not { } signature) return null;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(member);
        var at = !string.Equals(member.Name, ".ctor", StringComparison.Ordinal) && signature.HasThis ? 1 : 0;
        foreach (var parameter in signature.ParameterTypes)
        {
            if (parameter.InstantiateGenericTypes(generics) is ByReferenceTypeSignature
                {
                    BaseType: TypeDefOrRefSignature { Type: TypeDefinition machine } passed
                }
                && AsyncBuilderMarshal.IsStateMachine(passed))
                return (at, machine);

            at++;
        }

        return null;
    }

    private static IMethodDescriptor ReplaceStateMachineArguments(ModuleDefinition module, IMethodDescriptor member)
    {
        if (member is not MethodSpecification { Signature: { } instance, Method: { } method }) return member;

        var replaced = false;
        var arguments = new TypeSignature[instance.TypeArguments.Count];
        for (var at = 0; at < arguments.Length; at++)
        {
            if (AsyncBuilderMarshal.IsStateMachine(instance.TypeArguments[at]))
            {
                arguments[at] = FakeFrameInterface(module);
                replaced = true;

                continue;
            }

            arguments[at] = instance.TypeArguments[at];
        }

        return replaced
            ? new MethodSpecification(method, new GenericInstanceMethodSignature(arguments))
            : member;
    }

    private static TypeSignature FakeFrameInterface(ModuleDefinition module)
    {
        return new TypeReference(
                module,
                module.CorLibTypeFactory.CorLibScope
                ?? throw new EmissionException(
                    "This module references no core library and no stand-in for an activation can be reached."),
                FakeFrameNamespace,
                FakeFrameName)
            .ToTypeSignature(false);
    }

    private static TypeSignature Valued(TypeSignature declared)
    {
        return declared is ByReferenceTypeSignature reference ? reference.BaseType : declared;
    }

    private static bool IsHostObject(TypeSignature declared)
    {
        return !declared.IsVoid()
               && declared is not (PointerTypeSignature or GenericParameterSignature
                   or FunctionPointerTypeSignature)
               && Numbered(declared) is null;
    }

    private static bool TryPass(
        TypeSignature declared, bool held, bool receiver, DissolvedObjects dissolved, out PassedValue passed)
    {
        passed = new PassedValue(declared, ElementType.I8, held, Reading.Plain);
        var byReference = declared is ByReferenceTypeSignature;
        var valued = Valued(declared);

        if (valued is PointerTypeSignature or GenericParameterSignature or FunctionPointerTypeSignature)
            return false;

        // A number is passed as itself. This includes an enum of this module.
        if (Numbered(valued) is { } element)
        {
            passed = new PassedValue(
                valued, element, false, byReference || receiver ? Reading.Addressed : Reading.Plain);

            return !held;
        }

        // A dissolved type's objects live in engine memory and a host box holds one only if the host receives a holder
        // for each. State machines were handled earlier through stand-ins. Undissolved types of this module belong to
        // the host.
        if (valued is TypeDefOrRefSignature { Type: TypeDefinition }
            && (valued.IsValueType || (dissolved.Dissolves(valued) && !dissolved.HolderTypes.IsHostObject(valued))))
            return false;

        passed = new PassedValue(
            valued,
            ElementType.I8,
            true,
            receiver && valued.IsValueType
                ? Reading.Addressed
                : byReference
                    ? Reading.Copied
                    : Reading.Plain);

        return held;
    }

    private static bool ReturnsHost(
        TypeSignature declared, bool held, DissolvedObjects dissolved, out Returned returned)
    {
        returned = new Returned(ElementType.Void, held, null);
        if (declared is ByReferenceTypeSignature or PointerTypeSignature or GenericParameterSignature
            or FunctionPointerTypeSignature)
            return false;

        if (declared.IsVoid()) return !held;

        if (Numbered(declared) is { } element)
        {
            returned = new Returned(element, false, null);

            return !held;
        }

        if (declared is TypeDefOrRefSignature { Type: TypeDefinition }
            && (declared.IsValueType || (dissolved.Dissolves(declared) && !dissolved.HolderTypes.IsHostObject(declared))))
            return false;

        returned = new Returned(
            ElementType.Object, true, declared.IsValueType ? declared : null);

        return held;
    }

    private static ElementType? Numbered(TypeSignature declared)
    {
        if (declared is CorLibTypeSignature corlib)
            return corlib.ElementType switch
            {
                ElementType.Boolean or ElementType.Char
                    or ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
                    or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8
                    or ElementType.I or ElementType.U or ElementType.R4 or ElementType.R8 =>
                    corlib.ElementType,
                _ => null
            };

        return declared is TypeDefOrRefSignature { Type: { } named }
               && named.EnumUnderlyingType() is CorLibTypeSignature over
            ? over.ElementType
            : null;
    }

    private static IMethodDescriptor Bits(ReferenceImporter importer, bool outward)
    {
        return importer.ImportMethod(
            outward
                ? typeof(BitConverter).GetMethod(nameof(BitConverter.DoubleToInt64Bits), [typeof(double)])!
                : typeof(BitConverter).GetMethod(nameof(BitConverter.Int64BitsToDouble), [typeof(long)])!);
    }

    private enum Reading
    {
        Plain,

        /// <summary>The address of the value for a member that writes through it.</summary>
        Addressed,

        /// <summary>The address of a copy for a member that only reads through it.</summary>
        Copied
    }

    private readonly record struct PassedValue(
        TypeSignature Declared, ElementType Element, bool IsHostObject, Reading Reading);

    private readonly record struct Returned(ElementType Element, bool IsHostObject, TypeSignature? Boxed);
}
