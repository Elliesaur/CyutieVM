using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Adds and recognises the identity calls that mark a tested value as the host's or as one of the program's
///     objects.
/// </summary>
internal static class HostObjectMark
{
    private const string HolderName = "HeldObjects";

    private const string HeldName = "Held";

    private const string OwnedName = "Owned";

    private static readonly ConditionalWeakTable<ModuleDefinition, Marks> Added = new();

    public static MethodDefinition HeldBy(ModuleDefinition module)
    {
        return Added.GetValue(module, Add).Held;
    }

    public static MethodDefinition OwnedBy(ModuleDefinition module)
    {
        return Added.GetValue(module, Add).Owned;
    }

    public static bool IsHeld(IMethodDescriptor? callee)
    {
        return IsMark(callee, HeldName);
    }

    public static bool IsOwned(IMethodDescriptor? callee)
    {
        return IsMark(callee, OwnedName);
    }

    // Identities are recognised by name and shape because another level reads the written module.
    private static bool IsMark(IMethodDescriptor? callee, string name)
    {
        return callee is MethodDefinition
        {
            IsStatic: true, DeclaringType: { Namespace: null or { Length: 0 }, Name.Value: HolderName } holder
        } method
               && method.Name == name
               && holder.DeclaringType is null
               && method.Signature is { ParameterTypes: [{ } taken], ReturnType: { } returned }
               && taken.IsTypeOf("System", "Object") && returned.IsTypeOf("System", "Object");
    }

    // A module that a level beneath wrote may already contain the holder with one or both marks.
    private static Marks Add(ModuleDefinition module)
    {
        var holder = module.TopLevelTypes.FirstOrDefault(type => type.Namespace is null or { Length: 0 }
                                                                 && type.Name == HolderName);
        if (holder is null)
        {
            holder = new TypeDefinition(null, HolderName,
                TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
                module.CorLibTypeFactory.Object.Type);
            module.TopLevelTypes.Add(holder);
        }

        return new Marks(MarkOf(holder, HeldName), MarkOf(holder, OwnedName));
    }

    private static MethodDefinition MarkOf(TypeDefinition holder, string name)
    {
        return holder.Methods.FirstOrDefault(method => IsMark(method, name)) ?? Identity(holder, name);
    }

    // The body returns its argument in case the lowering does not recognise a call.
    private static MethodDefinition Identity(TypeDefinition holder, string name)
    {
        var corlib = holder.DeclaringModule!.CorLibTypeFactory;
        var mark = new MethodDefinition(name,
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.Object, [corlib.Object]));
        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Ret);
        mark.CilMethodBody = body;
        holder.Methods.Add(mark);
        mark.Parameters.PullUpdatesFromMethodSignature();

        return mark;
    }

    private sealed record Marks(MethodDefinition Held, MethodDefinition Owned);
}
