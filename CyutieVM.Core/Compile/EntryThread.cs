using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile;

/// <summary>Runs an executable's entry on a dedicated thread whose stack is large enough for deep recursion.</summary>
internal static class EntryThread
{
    public const int StackBytes = 32 << 20;

    private const int NameCount = 6;

    /// <summary>Declares the thread's entry and state on the entry's type and makes it the module's entry.</summary>
    public static MethodDefinition Wrap(
        ModuleDefinition module, MethodDefinition entry, MethodDefinition declared, KeySchedule keys,
        InjectedNameStyle style, MethodDefinition? ahead)
    {
        var holder = entry.DeclaringType
                     ?? throw new ArgumentException("The entry is declared on no type.", nameof(entry));

        var signature = entry.Signature
                        ?? throw new ArgumentException("The entry has no signature.", nameof(entry));

        var names = RuntimeRenamer.DrawEmittedNames(keys, NameCount, "entry-thread", style);
        var importer = module.DefaultImporter;
        var corlib = module.CorLibTypeFactory;
        var hasParameters = signature.ParameterTypes.Count > 0;

        // A process whose entry returns nothing ends with the exit code the program set.
        var returnsValue = declared.Signature?.ReturnsValue == true;

        FieldDefinition Field(string name, TypeSignature type)
        {
            var field = new FieldDefinition(name, FieldAttributes.Private | FieldAttributes.Static, type);
            holder.Fields.Add(field);

            return field;
        }

        var cultureType = importer.ImportTypeSignature(typeof(CultureInfo));
        var arguments = hasParameters ? Field(names[0], signature.ParameterTypes[0]) : null;
        var result = returnsValue ? Field(names[1], corlib.Int32) : null;
        var culture = Field(names[2], cultureType);
        var interfaceCulture = Field(names[3], cultureType);

        var runs = Runs(module, holder, names[4], entry, arguments, result, culture, interfaceCulture);
        TypeSignature returned = returnsValue ? corlib.Int32 : corlib.Void;
        var wrapper = new MethodDefinition(
            names[5],
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            hasParameters
                ? MethodSignature.CreateStatic(returned, [signature.ParameterTypes[0]])
                : MethodSignature.CreateStatic(returned));

        holder.Methods.Add(wrapper);
        var body = new CilMethodBody { InitializeLocals = true };
        wrapper.CilMethodBody = body;
        var thread = new CilLocalVariable(importer.ImportTypeSignature(typeof(Thread)));
        body.LocalVariables.Add(thread);
        var il = body.Instructions;

        if (arguments is not null)
        {
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Stsfld, arguments);
        }

        il.Add(CilOpCodes.Call, Method(importer, typeof(CultureInfo), "get_CurrentCulture"));
        il.Add(CilOpCodes.Stsfld, culture);
        il.Add(CilOpCodes.Call, Method(importer, typeof(CultureInfo), "get_CurrentUICulture"));
        il.Add(CilOpCodes.Stsfld, interfaceCulture);

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ldftn, runs);
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(ThreadStart).GetConstructor([typeof(object), typeof(IntPtr)])
            ?? throw new NotSupportedException("The host has no way to create a thread start delegate.")));
        il.Add(CilOpCodes.Ldc_I4, StackBytes);
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(Thread).GetConstructor([typeof(ThreadStart), typeof(int)])
            ?? throw new NotSupportedException("The host has no thread constructor taking a stack size.")));
        il.Add(CilOpCodes.Stloc, thread);

        if (declared.HasCustomAttribute("System", "STAThreadAttribute"))
        {
            il.Add(CilOpCodes.Ldloc, thread);
            il.Add(CilOpCodes.Ldc_I4, (int)ApartmentState.STA);
            il.Add(CilOpCodes.Callvirt, Method(importer, typeof(Thread), nameof(Thread.TrySetApartmentState)));
            il.Add(CilOpCodes.Pop);
        }

        il.Add(CilOpCodes.Ldloc, thread);
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Start), Type.EmptyTypes)
            ?? throw new NotSupportedException("The host has no way to start a thread.")));
        if (ahead is not null) il.Add(CilOpCodes.Call, ahead);
        il.Add(CilOpCodes.Ldloc, thread);
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Join), Type.EmptyTypes)
            ?? throw new NotSupportedException("The host has no way to wait on a thread.")));

        if (result is not null) il.Add(CilOpCodes.Ldsfld, result);
        il.Add(CilOpCodes.Ret);

        module.ManagedEntryPointMethod = wrapper;

        return wrapper;
    }

    private static MethodDefinition Runs(
        ModuleDefinition module, TypeDefinition holder, string name, MethodDefinition entry,
        FieldDefinition? arguments, FieldDefinition? result, FieldDefinition culture,
        FieldDefinition interfaceCulture)
    {
        var importer = module.DefaultImporter;
        var runs = new MethodDefinition(
            name,
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void));

        holder.Methods.Add(runs);
        var body = new CilMethodBody { InitializeLocals = true };
        runs.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldsfld, culture);
        il.Add(CilOpCodes.Call, Method(importer, typeof(CultureInfo), "set_CurrentCulture"));
        il.Add(CilOpCodes.Ldsfld, interfaceCulture);
        il.Add(CilOpCodes.Call, Method(importer, typeof(CultureInfo), "set_CurrentUICulture"));
        if (arguments is not null) il.Add(CilOpCodes.Ldsfld, arguments);
        il.Add(CilOpCodes.Call, entry);
        if (result is null) il.Add(CilOpCodes.Pop);
        else il.Add(CilOpCodes.Stsfld, result);

        il.Add(CilOpCodes.Ret);

        return runs;
    }

    private static IMethodDescriptor Method(ReferenceImporter importer, Type type, string name)
    {
        return importer.ImportMethod(
            type.GetMethod(name)
            ?? throw new NotSupportedException($"The host has no member '{name}' of {type.FullName}."));
    }
}
