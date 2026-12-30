using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Collects the instructions of one pointer site.</summary>
internal sealed class PointerCode
{
    private readonly BodyEdit _edit;

    public PointerCode(PointerSite site, BodyEdit edit, List<CilInstruction> il)
    {
        Site = site;
        _edit = edit;
        Il = il;
        Start = edit.Fresh(StackWidth.Wide);
        Left = edit.Fresh(StackWidth.Wide);
    }

    public PointerSite Site { get; }

    public List<CilInstruction> Il { get; }

    /// <summary>Gets the local that receives the address.</summary>
    public CilLocalVariable Start { get; }

    /// <summary>Gets the local that holds how many bytes may be read from the address.</summary>
    public CilLocalVariable Left { get; }

    public ModuleDefinition Module => Site.Record.DeclaringModule!;

    public CorLibTypeFactory Types => Module.CorLibTypeFactory;

    private ReferenceImporter Importer => Module.DefaultImporter;

    public void Add(CilOpCode code, object? operand = null)
    {
        Il.Add(new CilInstruction(code, operand));
    }

    public CilLocalVariable Local(TypeSignature type)
    {
        return _edit.Body.Declare(new CilLocalVariable(type));
    }

    public CilLocalVariable Local(Type type)
    {
        return Local(Importer.ImportTypeSignature(type));
    }

    public IMethodDescriptor Public(MethodBase method)
    {
        return Importer.ImportMethod(method);
    }

    public ITypeDefOrRef Core(string ns, string name)
    {
        return Site.Library.CreateTypeReference(ns, name).ImportWith(Importer);
    }

    public void Call(ITypeDefOrRef type, string name, TypeSignature returns, params TypeSignature[] takes)
    {
        var method = new MemberReference(type, name, MethodSignature.CreateStatic(returns, takes));
        Add(CilOpCodes.Call, method.ImportWith(Importer));
    }

    public void Field(ITypeDefOrRef type, string name, TypeSignature holds)
    {
        Add(CilOpCodes.Ldfld, new MemberReference(type, name, new FieldSignature(holds)).ImportWith(Importer));
    }

    public CilLocalVariable Handle(IMetadataMember member)
    {
        var local = Local(member switch
        {
            ITypeDefOrRef => typeof(RuntimeTypeHandle),
            IMethodDescriptor => typeof(RuntimeMethodHandle),
            _ => typeof(RuntimeFieldHandle)
        });
        Add(CilOpCodes.Ldtoken, member);
        Add(CilOpCodes.Stloc, local);

        return local;
    }

    /// <summary>Pushes the <c>Value</c> of the handle of a member.</summary>
    public void Value(IMetadataMember member)
    {
        var handle = member switch
        {
            ITypeDefOrRef => typeof(RuntimeTypeHandle),
            IMethodDescriptor => typeof(RuntimeMethodHandle),
            _ => typeof(RuntimeFieldHandle)
        };
        Add(CilOpCodes.Ldloca, Handle(member));
        Add(CilOpCodes.Call, Importer.ImportMethod(handle.GetProperty("Value")!.GetMethod!));
    }

    /// <summary>
    ///     Pushes the handle of a member wrapped in the struct private methods expect and returns the struct type.
    /// </summary>
    public TypeSignature Internal(IMetadataMember member)
    {
        var wrapper = Core(
            "System", member is IMethodDescriptor ? "RuntimeMethodHandleInternal" : "RuntimeFieldHandleInternal");
        var value = Local(Types.IntPtr);
        Value(member);
        Add(CilOpCodes.Stloc, value);
        Add(CilOpCodes.Ldloca, value);
        Add(CilOpCodes.Ldobj, wrapper);

        return wrapper.ToTypeSignature(true);
    }

    /// <summary>Pushes the reflection object of a member.</summary>
    public void Member(IMetadataMember member)
    {
        Add(CilOpCodes.Ldtoken, member);
        Add(CilOpCodes.Call, Public(member switch
        {
            ITypeDefOrRef => typeof(Type).GetMethod(
                nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!,
            IMethodDescriptor => typeof(MethodBase).GetMethod(
                nameof(MethodBase.GetMethodFromHandle), [typeof(RuntimeMethodHandle)])!,
            _ => typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetFieldFromHandle), [typeof(RuntimeFieldHandle)])!
        }));
    }

    /// <summary>Stores the pointer in a local as the address.</summary>
    public void TakeFrom(CilLocalVariable pointer)
    {
        Add(CilOpCodes.Ldloc, pointer);
        Take();
    }

    /// <summary>Stores the pointer on the stack as the address.</summary>
    public void Take()
    {
        Add(CilOpCodes.Conv_U8);
        Add(CilOpCodes.Stloc, Start);
    }

    public void StopAtMetadataEnd()
    {
        var blob = Local(Types.Byte.MakePointerType());
        var size = _edit.Fresh(StackWidth.Narrow);
        Member(Site.Record.DeclaringType!);
        Add(CilOpCodes.Callvirt, Public(typeof(Type).GetProperty(nameof(Type.Assembly))!.GetMethod!));
        Add(CilOpCodes.Ldloca, blob);
        Add(CilOpCodes.Ldloca, size);
        Add(CilOpCodes.Call, Public(typeof(System.Reflection.Metadata.AssemblyExtensions)
            .GetMethod(nameof(System.Reflection.Metadata.AssemblyExtensions.TryGetRawMetadata))!));
        Add(CilOpCodes.Pop);
        Add(CilOpCodes.Ldloc, blob);
        Add(CilOpCodes.Conv_U8);
        Add(CilOpCodes.Ldloc, size);
        Add(CilOpCodes.Conv_I8);
        Add(CilOpCodes.Add);
        Add(CilOpCodes.Ldloc, Start);
        Add(CilOpCodes.Sub);
        Add(CilOpCodes.Stloc, Left);
    }
}
