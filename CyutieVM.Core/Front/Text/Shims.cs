using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Text;

/// <summary>Places an owned method in front of each host call that takes or returns a string.</summary>
internal sealed class Shims
{
    private const string ShimPrefix = "Across";

    private readonly TypeDefinition _host;
    private readonly ModuleDefinition _module;
    private readonly TypeSignature _runs;
    private readonly Dictionary<string, MethodDefinition> _standing = new(StringComparer.Ordinal);

    public Shims(ModuleDefinition module, TypeDefinition host)
    {
        _module = module;
        _host = host;
        _runs = module.CorLibTypeFactory.Char.MakeSzArrayType();
    }

    public MethodDefinition For(IMethodDescriptor called, CilOpCode reached)
    {
        var key = $"{called.FullName}/{reached.Code}";
        if (_standing.TryGetValue(key, out var current)) return current;

        var made = Written(called, reached);
        _standing[key] = made;
        _host.Methods.Add(made);

        return made;
    }

    private MethodDefinition Written(IMethodDescriptor called, CilOpCode reached)
    {
        var signature = called.Signature!;
        var makes = called.Name?.ToString() == ".ctor";
        List<TypeSignature> takes = [];

        // A value type's receiver arrives as its address. A call site has already pushed it.
        var received = false;
        if (signature.HasThis && !makes)
        {
            var named = called.DeclaringType!.ToTypeDefOrRef();
            var receiver = named.ToTypeSignature(Valued(named));

            // A string member takes its receiver as a run that no signature lists. The shim turns it into a string.
            received = named.IsTypeOf("System", "String");
            takes.Add(received
                ? _runs
                : receiver is { IsValueType: true } ? receiver.MakeByReferenceType() : receiver);
        }

        var receives = takes.Count;
        takes.AddRange(signature.ParameterTypes.Select(one => StringRunRewrite.Substituted(one, _runs)));
        var made = called.DeclaringType!.ToTypeDefOrRef();

        // A constructor of a string returns one although its signature says nothing about it.
        var returned = !makes ? signature.ReturnType
            : made.IsTypeOf("System", "String") ? _module.CorLibTypeFactory.String
            : made.ToTypeSignature(Valued(made));

        var shim = new MethodDefinition(
            $"{ShimPrefix}{_standing.Count:x}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(StringRunRewrite.Substituted(returned, _runs), takes));

        var code = new CilMethodBody();
        for (var at = 0; at < takes.Count; at++)
        {
            // The host cannot read an engine address. The value type receiver is copied out and the host gets the
            // copy's address.
            if (at < receives && takes[at] is ByReferenceTypeSignature { BaseType: var valued })
            {
                var copy = new CilLocalVariable(valued);
                code.LocalVariables.Add(copy);
                code.Instructions.Add(CilOpCodes.Ldarg, shim.Parameters[at]);
                code.Instructions.Add(CilOpCodes.Ldobj, valued.ToTypeDefOrRef());
                code.Instructions.Add(CilOpCodes.Stloc, copy);
                code.Instructions.Add(CilOpCodes.Ldloca, copy);

                continue;
            }

            code.Instructions.Add(CilOpCodes.Ldarg, shim.Parameters[at]);
            if (at < receives)
            {
                if (received)
                    code.Instructions.Add(
                        CilOpCodes.Call, RoutineCloner.FindMethod(_host, nameof(TextMarshal.Text)));

                continue;
            }

            if (Making(signature.ParameterTypes[at - receives]) is { } making)
                code.Instructions.Add(CilOpCodes.Call, RoutineCloner.FindMethod(_host, making));
        }

        code.Instructions.Add(
            makes ? CilOpCodes.Newobj : reached, _module.DefaultImporter.ImportMethod(called));
        if (Reading(returned) is { } reading)
            code.Instructions.Add(CilOpCodes.Call, RoutineCloner.FindMethod(_host, reading));

        code.Instructions.Add(CilOpCodes.Ret);
        shim.CilMethodBody = code;
        code.Instructions.OptimizeMacros();

        return shim;
    }

    private static string? Making(TypeSignature type)
    {
        if (Stringed(type)) return nameof(TextMarshal.Text);

        return type is SzArrayTypeSignature array && Stringed(array.BaseType)
            ? nameof(TextMarshal.Texts)
            : null;
    }

    private static string? Reading(TypeSignature type)
    {
        if (Stringed(type)) return nameof(TextMarshal.Run);

        return type is SzArrayTypeSignature array && Stringed(array.BaseType)
            ? nameof(TextMarshal.Runs)
            : null;
    }

    private static bool Stringed(TypeSignature? type)
    {
        return type is CorLibTypeSignature { ElementType: ElementType.String };
    }

    private bool Valued(ITypeDefOrRef named)
    {
        return named.TryResolve(_module.RuntimeContext, out var resolved) && resolved.IsValueType;
    }
}
