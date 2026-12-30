using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Implements <c>object.MemberwiseClone</c> for program objects because the host holds only stand-ins.
/// </summary>
internal sealed class MemberwiseCloneRewrite : IInputRewrite
{
    private const string CopyName = "<>MemberwiseCopy";

    private const string FieldsName = "<>CopyFields";

    private readonly Dictionary<TypeDefinition, MethodDefinition?> _copies = new(ReferenceEqualityComparer.Instance);

    private TypeDefinition? _token;

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        foreach (var body in module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>().ToList())
        foreach (var call in body.Instructions.Where(IsMemberwiseClone).ToList())
        {
            if (LiftedBody.Of(body).Stack.Find(call, 0) is not { } receiver
                || StackProducers.TypeOf(receiver, body) is not TypeDefOrRefSignature { Type: TypeDefinition held }
                || RootOf(module, held) is not { } root
                || CopyOf(module, root) is not { } copy)
                continue;

            call.OpCode = CilOpCodes.Callvirt;
            call.Operand = copy;
        }
    }

    private static bool IsMemberwiseClone(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor called }
               && called.Name == "MemberwiseClone"
               && called.DeclaringType?.IsTypeOf("System", "Object") == true;
    }

    // Returns the topmost class of the program above this one or null if the chain does not end at object.
    private static TypeDefinition? RootOf(ModuleDefinition module, TypeDefinition type)
    {
        var root = type;
        while (root.BaseType is { } above)
        {
            if (above.IsTypeOf("System", "Object")) return root.IsValueType ? null : root;
            if (above.ResolveDefinition() is not { } next || !ReferenceEquals(next.DeclaringModule, module))
                return null;

            root = next;
        }

        return null;
    }

    // A family with a generic class or a finalizer gets no copy.
    private MethodDefinition? CopyOf(ModuleDefinition module, TypeDefinition root)
    {
        if (_copies.TryGetValue(root, out var known)) return known;

        var family = module.GetAllTypes().Where(type => Descends(type, root)).ToList();
        if (family.Any(type => type.GenericParameters.Count > 0 || type.Methods.Any(IsFinalizer)))
            return _copies[root] = null;

        _token ??= AddToken(module);
        Dictionary<TypeDefinition, Members> members = new(ReferenceEqualityComparer.Instance);
        foreach (var type in family.OrderBy(type => Depth(type, root)))
        {
            var above = ReferenceEquals(type, root) ? null : members[type.BaseType!.ResolveDefinition()!];
            members[type] = AddMembers(module, type, above, _token);
        }

        var copy = AddCopies(module, root, family, members);

        return _copies[root] = copy;
    }

    private static bool Descends(TypeDefinition type, TypeDefinition root)
    {
        for (TypeDefinition? at = type; at is not null; at = at.BaseType?.ResolveDefinition())
            if (ReferenceEquals(at, root))
                return true;

        return false;
    }

    private static int Depth(TypeDefinition type, TypeDefinition root)
    {
        var depth = 0;
        for (var at = type; !ReferenceEquals(at, root); at = at.BaseType!.ResolveDefinition()!) depth++;

        return depth;
    }

    private static bool IsFinalizer(MethodDefinition method)
    {
        return method is { Name.Value: "Finalize", IsVirtual: true, Parameters.Count: 0 };
    }

    private static TypeDefinition AddToken(ModuleDefinition module)
    {
        var token = new TypeDefinition(
            null, "<>CopyToken", TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Abstract,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(token);

        return token;
    }

    // The new constructor stores nothing so that no field initializer runs again.
    private static Members AddMembers(
        ModuleDefinition module, TypeDefinition type, Members? above, TypeDefinition token)
    {
        var importer = module.DefaultImporter;
        var blank = new MethodDefinition(
            ".ctor",
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(module.CorLibTypeFactory.Void, [token.ToTypeSignature()]));
        blank.CilMethodBody = new CilMethodBody();
        var making = blank.CilMethodBody.Instructions;
        making.Add(CilOpCodes.Ldarg_0);
        if (above is null)
        {
            making.Add(CilOpCodes.Call, importer.ImportMethod(typeof(object).GetConstructor(Type.EmptyTypes)!));
        }
        else
        {
            making.Add(CilOpCodes.Ldarg_1);
            making.Add(CilOpCodes.Call, above.Blank);
        }

        making.Add(CilOpCodes.Ret);
        type.Methods.Add(blank);

        var fields = new MethodDefinition(
            FieldsName,
            MethodAttributes.Assembly | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(module.CorLibTypeFactory.Void, [type.ToTypeSignature()]));
        fields.CilMethodBody = new CilMethodBody();
        var copying = fields.CilMethodBody.Instructions;
        foreach (var field in type.Fields.Where(field => !field.IsStatic))
        {
            copying.Add(CilOpCodes.Ldarg_1);
            copying.Add(CilOpCodes.Ldarg_0);
            copying.Add(CilOpCodes.Ldfld, field);
            copying.Add(CilOpCodes.Stfld, field);
        }

        if (above is not null)
        {
            copying.Add(CilOpCodes.Ldarg_0);
            copying.Add(CilOpCodes.Ldarg_1);
            copying.Add(CilOpCodes.Call, above.Fields);
        }

        copying.Add(CilOpCodes.Ret);
        type.Methods.Add(fields);

        return new Members(blank, fields);
    }

    private static MethodDefinition AddCopies(
        ModuleDefinition module, TypeDefinition root, IReadOnlyList<TypeDefinition> family,
        IReadOnlyDictionary<TypeDefinition, Members> members)
    {
        MethodDefinition? declared = null;
        foreach (var type in family)
        {
            var introduces = ReferenceEquals(type, root);
            if (type.IsAbstract && !introduces) continue;

            var attributes = MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.Virtual
                             | (introduces ? MethodAttributes.NewSlot : MethodAttributes.ReuseSlot)
                             | (type.IsAbstract ? MethodAttributes.Abstract : 0);
            var copy = new MethodDefinition(
                CopyName, attributes, MethodSignature.CreateInstance(module.CorLibTypeFactory.Object));
            if (!type.IsAbstract)
            {
                copy.CilMethodBody = new CilMethodBody();
                var copied = new CilLocalVariable(type.ToTypeSignature());
                copy.CilMethodBody.LocalVariables.Add(copied);
                var code = copy.CilMethodBody.Instructions;
                code.Add(CilOpCodes.Ldnull);
                code.Add(CilOpCodes.Newobj, members[type].Blank);
                code.Add(CilOpCodes.Stloc, copied);
                code.Add(CilOpCodes.Ldarg_0);
                code.Add(CilOpCodes.Ldloc, copied);
                code.Add(CilOpCodes.Call, members[type].Fields);
                code.Add(CilOpCodes.Ldloc, copied);
                code.Add(CilOpCodes.Ret);
            }

            type.Methods.Add(copy);
            if (introduces) declared = copy;
        }

        return declared!;
    }

    private sealed record Members(MethodDefinition Blank, MethodDefinition Fields);
}
