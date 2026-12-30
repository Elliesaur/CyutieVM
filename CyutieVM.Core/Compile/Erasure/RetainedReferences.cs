using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>Tracks every same-module definition that code surviving erasure still names.</summary>
internal sealed class RetainedReferences
{
    // A static can be removed while its type survives and is pinned on its own.
    private readonly HashSet<FieldDefinition> _fields = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MethodDefinition> _methods = new(ReferenceEqualityComparer.Instance);
    private readonly FallbackRenaming _renaming;
    private readonly SignatureComparer _signatures = new();
    private readonly HashSet<TypeDefinition> _types = new(ReferenceEqualityComparer.Instance);

    // Types referred to by a surviving body.
    private readonly HashSet<TypeDefinition> _bodyTypes = new(ReferenceEqualityComparer.Instance);

    // Reflection can create an instance from a loaded token without a constructor.
    private readonly HashSet<TypeDefinition> _loadedTokens = new(ReferenceEqualityComparer.Instance);
    private bool _inBody;

    public RetainedReferences(FallbackRenaming renaming)
    {
        _renaming = renaming;
    }

    public bool Names(MethodDefinition method)
    {
        return _methods.Contains(method);
    }

    public bool Names(FieldDefinition field)
    {
        return _fields.Contains(field);
    }

    public bool Names(TypeDefinition type)
    {
        return _types.Contains(type);
    }

    public bool IsNamedByBody(TypeDefinition type)
    {
        return _bodyTypes.Contains(type);
    }

    /// <summary>Returns a snapshot that is safe to walk while the set grows.</summary>
    public MethodDefinition[] NamedMethods()
    {
        return [.. _methods];
    }

    /// <summary>Records a method and its declaring type as used.</summary>
    public void Pin(MethodDefinition method)
    {
        AddMethod(method);
    }

    /// <summary>Records that a type survives with its members.</summary>
    public void PinType(TypeDefinition type)
    {
        AddType(type);
    }

    // Everything a kept method refers to must be walked or it can be erased.
    public void WalkRetainedBody(MethodDefinition method)
    {
        if (method.Signature is { } signature)
        {
            AddSig(signature.ReturnType);
            foreach (var parameter in signature.ParameterTypes) AddSig(parameter);
        }

        // A dangling constraint does not fail at writing time. The CLR rejects the type later at load or JIT.
        foreach (var parameter in method.GenericParameters)
        foreach (var constraint in parameter.Constraints)
            AddType(constraint.Constraint);

        if (method.CilMethodBody is not { } body) return;

        _inBody = true;
        try
        {
            WalkBody(body);
        }
        finally
        {
            _inBody = false;
        }
    }

    /// <summary>Records each enum of this module used by a framework member that a body calls.</summary>
    public void WalkCrossings(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return;

        foreach (var instruction in body.Instructions)
        foreach (var type in FrameworkSignatures(instruction.Operand))
        foreach (var named in EnumsIn(type))
            AddType(named);
    }

    private void WalkBody(CilMethodBody body)
    {
        foreach (var local in body.LocalVariables) AddSig(local.VariableType);
        foreach (var handler in body.ExceptionHandlers) AddType(handler.ExceptionType);

        // MemberReference must be matched before IMethodDescriptor or a field reference is taken for a method.
        foreach (var ins in body.Instructions)
        {
            if (ins.OpCode.Code == CilCode.Ldtoken
                && OwnDefinitions.FindType(ins.Operand as ITypeDefOrRef) is { } loaded)
                _loadedTokens.Add(loaded);

            switch (ins.Operand)
            {
                case MemberReference mr: AddMemberRef(mr); break;
                case MethodSpecification ms: AddMethod(ms); break;
                case MethodDefinition md: AddMethod(md); break;
                case FieldDefinition fd: AddField(fd); break;
                case ITypeDefOrRef type: AddType(type); break;
                case StandAloneSignature sas
                    when sas.Signature is MethodSignature calli:
                    AddSig(calli.ReturnType);
                    foreach (var parameter in calli.ParameterTypes) AddSig(parameter);
                    break;
                case TypeSignature sig: AddSig(sig); break;
                case IMethodDescriptor method2: AddMethod(method2); break;
                case IFieldDescriptor field: AddField(field); break;
            }
        }
    }

    // Custom attributes are not walked because MetadataEraser dissolves them.
    public void WalkRetainedType(TypeDefinition type)
    {
        AddType(type.BaseType);
        foreach (var impl in type.Interfaces) AddType(impl.Interface);
        AddType(type.DeclaringType);
        foreach (var parameter in type.GenericParameters)
        foreach (var constraint in parameter.Constraints)
            AddType(constraint.Constraint);
        foreach (var field in type.Fields)
            AddSig(field.Signature?.FieldType);
        foreach (var property in type.Properties)
        {
            if (property.Signature is { } psig)
            {
                AddSig(psig.ReturnType);
                foreach (var parameter in psig.ParameterTypes) AddSig(parameter);
            }

            // Accessors are not pinned here. A property whose accessor is erased goes with it.
        }

        // A method without a body is never walked and its signature is read here.
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not null || IsOwnInterfaceMember(method)) continue;

            AddSignature(method);
        }

        foreach (var @event in type.Events) AddType(@event.EventType);

        // A dangling MethodImpl is written without error but the CLR rejects the type at load. The bodies are walked
        // once the type can have an instance.
        foreach (var impl in ForeignImplementations(type)) AddMethod(impl.Declaration);
    }

    public void WalkImplementations(TypeDefinition type)
    {
        foreach (var impl in ForeignImplementations(type)) AddMethod(impl.Body);
    }

    public bool LoadsToken(TypeDefinition type)
    {
        return _loadedTokens.Contains(type);
    }

    /// <summary>
    ///     Returns the explicit implementations of members of interfaces from outside the module. The plan handles the
    ///     module's own interfaces.
    /// </summary>
    public static IEnumerable<MethodImplementation> ForeignImplementations(TypeDefinition type)
    {
        return type.MethodImplementations.Where(impl =>
            OwnDefinitions.FindMethod(impl.Declaration) is not { } declared || !IsOwnInterfaceMember(declared));
    }

    // The type arguments, the declaring type and the signature of a framework member.
    private static IEnumerable<TypeSignature> FrameworkSignatures(object? operand)
    {
        IList<TypeSignature> arguments = operand is MethodSpecification { Signature: { } instantiation }
            ? instantiation.TypeArguments
            : [];
        if (operand is MethodSpecification { Method: var generic }) operand = generic;

        if (operand is not MemberReference { DeclaringType: { } owner } reference
            || OwnDefinitions.FindType(owner) is not null)
            yield break;

        foreach (var argument in arguments) yield return argument;
        if (owner is TypeSpecification { Signature: { } constructed }) yield return constructed;

        switch (reference.Signature)
        {
            case MethodSignature signature:
                yield return signature.ReturnType;
                foreach (var parameter in signature.ParameterTypes) yield return parameter;
                break;
            case FieldSignature field:
                yield return field.FieldType;
                break;
        }
    }

    private static IEnumerable<TypeDefinition> EnumsIn(TypeSignature? type)
    {
        switch (type)
        {
            case GenericInstanceTypeSignature generic:
                foreach (var named in generic.TypeArguments.SelectMany(EnumsIn)) yield return named;
                break;
            case TypeSpecificationSignature wrapper:
                foreach (var named in EnumsIn(wrapper.BaseType)) yield return named;
                break;
            case TypeDefOrRefSignature { Type: TypeDefinition { IsEnum: true } own }:
                yield return own;
                break;
        }
    }

    private void AddType(ITypeDefOrRef? type)
    {
        switch (type)
        {
            case TypeDefinition def:
                _types.Add(def);
                if (_inBody) _bodyTypes.Add(def);
                break;
            case TypeSpecification spec:
                AddSig(spec.Signature);
                break;
            // A same-module type is always a TypeDefinition in a signature and a TypeReference needs no pin.
        }
    }

    private void AddSig(TypeSignature? sig)
    {
        switch (sig)
        {
            case GenericInstanceTypeSignature gi:
                AddType(gi.GenericType);
                foreach (var arg in gi.TypeArguments) AddSig(arg);
                break;
            case TypeSpecificationSignature spec:
                AddSig(spec.BaseType);
                break;
            case TypeDefOrRefSignature tdr:
                AddType(tdr.Type);
                break;
            case FunctionPointerTypeSignature fp:
                if (fp.Signature is { } fpsig)
                {
                    AddSig(fpsig.ReturnType);
                    foreach (var parameter in fpsig.ParameterTypes) AddSig(parameter);
                }

                break;
        }
    }

    // The type arguments of a constructed generic type are pinned through DeclaringType.
    private void AddMemberRef(MemberReference? mr)
    {
        if (mr is null) return;
        AddType(mr.DeclaringType);
        switch (mr.Signature)
        {
            case MethodSignature msig:
                AddSig(msig.ReturnType);
                foreach (var parameter in msig.ParameterTypes) AddSig(parameter);

                // This reference has its own Name and has to follow the rename of its target.
                if (ResolveSameModuleMethod(mr) is { } resolvedMethod)
                {
                    _methods.Add(resolvedMethod);
                    AddType(resolvedMethod.DeclaringType);
                    if (resolvedMethod.Name is { } currentName && mr.Name != currentName)
                        mr.Name = currentName;
                }

                break;
            case FieldSignature fsig:
                AddSig(fsig.FieldType);

                if (ResolveSameModuleField(mr) is { } resolvedField)
                {
                    _fields.Add(resolvedField);
                    AddType(resolvedField.DeclaringType);
                }

                break;
        }
    }

    private void AddMethod(IMethodDescriptor? descriptor)
    {
        switch (descriptor)
        {
            case MethodDefinition m:
                if (_methods.Add(m) && IsOwnInterfaceMember(m)) AddSignature(m);
                AddType(m.DeclaringType);
                break;
            case MethodSpecification ms:
                AddMethod(ms.Method);
                if (ms.Signature is { } gsig)
                    foreach (var arg in gsig.TypeArguments)
                        AddSig(arg);
                break;
            case MemberReference mr:
                AddMemberRef(mr);
                break;
            // Any other IMethodDescriptor is a framework or unresolved reference. Never resolve one.
        }
    }

    public static bool IsOwnInterfaceMember(MethodDefinition method)
    {
        return method is { IsAbstract: true, DeclaringType.IsInterface: true };
    }

    private void AddSignature(MethodDefinition method)
    {
        if (method.Signature is not { } signature) return;

        AddSig(signature.ReturnType);
        foreach (var parameter in signature.ParameterTypes) AddSig(parameter);
    }

    private void AddField(IFieldDescriptor? descriptor)
    {
        switch (descriptor)
        {
            case FieldDefinition f:
                _fields.Add(f);
                AddType(f.DeclaringType);
                AddSig(f.Signature?.FieldType);
                break;
            case MemberReference mr:
                AddMemberRef(mr);
                break;
        }
    }

    // This avoids AsmResolver's Resolve because the fallbacks are already renamed.
    private MethodDefinition? ResolveSameModuleMethod(MemberReference mr)
    {
        if (mr.Signature is not MethodSignature msig) return null;
        if (OwnDefinitions.FindType(mr.DeclaringType)
            is not { } declaringType) return null;
        foreach (var candidate in declaringType.Methods)
        {
            var matchName = _renaming.NameBefore(candidate);
            if (matchName == mr.Name!.ToString() && candidate.Signature is { } candidateSig
                                                 && _signatures.Equals(candidateSig, msig))
                return candidate;
        }

        return null;
    }

    // A static of a constructed generic type is referred to by a MemberReference and would be erased without this. Only
    // the declaring type's own fields are searched because csc never refers to an inherited one.
    private FieldDefinition? ResolveSameModuleField(MemberReference mr)
    {
        if (mr.Signature is not FieldSignature fsig) return null;
        if (OwnDefinitions.FindType(mr.DeclaringType)
            is not { } declaringType) return null;
        foreach (var candidate in declaringType.Fields)
            if (candidate.Name?.ToString() == mr.Name?.ToString()
                && candidate.Signature is { } candidateSig
                && _signatures.Equals(candidateSig, fsig))
                return candidate;
        return null;
    }
}
