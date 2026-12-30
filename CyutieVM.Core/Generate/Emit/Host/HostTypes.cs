using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Contains the host's own types that a program names and returns each by its ordinal.</summary>
internal sealed class HostTypes
{
    private HostTypes(MethodDefinition names)
    {
        Names = names;
    }

    /// <summary>Gets the member that returns the type for an ordinal.</summary>
    public MethodDefinition Names { get; }

    public static HostTypes? DeclaredIn(IlTarget target, IReadOnlyDictionary<int, ITypeDefOrRef> types)
    {
        if (types.Count == 0) return null;

        List<ITypeDefOrRef> named = [];
        for (var ordinal = 0; ordinal < types.Count; ordinal++)
        {
            if (!types.TryGetValue(ordinal, out var type)) return null;

            named.Add(type);
        }

        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var reflected = module.DefaultImporter.ImportTypeSignature(typeof(Type));
        var run = new FieldDefinition(
            target.NextName(),
            EngineAccess.Field,
            reflected.MakeSzArrayType());

        target.Holder.Fields.Add(run);

        var names = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(reflected, [corlib.Int64]));

        target.Holder.Methods.Add(names);
        WriteNaming(module, names, run, named, reflected);

        return new HostTypes(names);
    }

    private static void WriteNaming(
        ModuleDefinition module,
        MethodDefinition names,
        FieldDefinition run,
        IReadOnlyList<ITypeDefOrRef> named,
        TypeSignature reflected)
    {
        var body = new CilMethodBody();
        names.CilMethodBody = body;
        body.InitializeLocals = true;
        var filled = new CilLocalVariable(reflected.MakeSzArrayType());
        body.LocalVariables.Add(filled);

        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var ready = new CilInstructionLabel();
        var nothing = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, run);
        il.Add(CilOpCodes.Brtrue, ready);
        il.Add(CilOpCodes.Ldc_I4, named.Count);
        il.Add(CilOpCodes.Newarr, reflected.ToTypeDefOrRef());
        il.Add(CilOpCodes.Stloc, filled);

        for (var ordinal = 0; ordinal < named.Count; ordinal++)
        {
            il.Add(CilOpCodes.Ldloc, filled);
            il.Add(CilOpCodes.Ldc_I4, ordinal);
            WriteType(il, importer, named[ordinal]);
            il.Add(CilOpCodes.Stelem_Ref);
        }

        il.Add(CilOpCodes.Ldloc, filled);
        il.Add(CilOpCodes.Stsfld, run);

        ready.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Blt, nothing);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, named.Count);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bge, nothing);
        il.Add(CilOpCodes.Ldsfld, run);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldelem_Ref);
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    /// <summary>
    /// Writes the host's own <see cref="Type" /> of one type. It is taken from a list of that type that the host makes.
    /// </summary>
    public static void WriteType(CilInstructionCollection il, ReferenceImporter importer, ITypeDefOrRef type)
    {
        if (SignatureOf(type) is not { } element)
        {
            il.Add(CilOpCodes.Ldtoken, importer.ImportType(type));
            il.Add(CilOpCodes.Call, Naming(importer));

            return;
        }

        var listed = new GenericInstanceTypeSignature(
            importer.ImportType(typeof(List<>)), false, [importer.ImportTypeSignature(element)]);
        il.Add(
            CilOpCodes.Newobj,
            new MemberReference(
                listed.ToTypeDefOrRef(),
                ".ctor",
                MethodSignature.CreateInstance(importer.TargetModule.CorLibTypeFactory.Void)));
        il.Add(
            CilOpCodes.Callvirt,
            importer.ImportMethod(
                typeof(object).GetMethod(nameof(object.GetType), Type.EmptyTypes)
                ?? throw new EmissionException("The host has no reading of a thing's own type.")));
        il.Add(
            CilOpCodes.Callvirt,
            importer.ImportMethod(
                typeof(Type).GetMethod(nameof(Type.GetGenericArguments), Type.EmptyTypes)
                ?? throw new EmissionException("The host has no reading of a type's arguments.")));
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ldelem_Ref);
    }

    private static TypeSignature? SignatureOf(ITypeDefOrRef type)
    {
        if (type is TypeSpecification { Signature: { } specified })
            return specified is PointerTypeSignature or ByReferenceTypeSignature ? null : specified;

        if (type.ResolveDefinition() is not { IsByRefLike: false } definition || definition.IsTypeOf("System", "Void"))
            return null;

        return type.ToTypeSignature(definition.IsValueType);
    }

    private static IMethodDescriptor Naming(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])
            ?? throw new EmissionException("The host has no reading of a type's token back as the type."));
    }
}
