using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites an entry that receives the host's own argument array so it copies it into an array of its own.
/// </summary>
internal static class HostArgumentsRewrite
{
    public static void Apply(MethodDefinition entry)
    {
        if (entry.CilMethodBody is not { } body) return;
        if ((entry as IModuleProvider).ContextModule is not { } module) return;
        if (entry.Signature?.ParameterTypes is not { Count: 1 } parameters) return;
        if (parameters[0] is not SzArrayTypeSignature { BaseType.ElementType: ElementType.String }) return;

        // The strings are read through the listing interfaces because a level above can tell their receiver apart at
        // run time.
        var corlib = module.CorLibTypeFactory;
        var length = new MemberReference(
            StringInterface(module, "ICollection`1"), "get_Count", MethodSignature.CreateInstance(corlib.Int32));
        var item = new GenericParameterSignature(GenericParameterType.Type, 0);
        var element = new MemberReference(
            StringInterface(module, "IList`1"), "get_Item", MethodSignature.CreateInstance(item, [corlib.Int32]));

        var count = new CilLocalVariable(corlib.Int32);
        var copy = new CilLocalVariable(parameters[0]);
        var at = new CilLocalVariable(corlib.Int32);
        body.LocalVariables.Add(count);
        body.LocalVariables.Add(copy);
        body.LocalVariables.Add(at);

        var passed = entry.Parameters[0];
        var instructions = body.Instructions;
        instructions.ExpandMacros();

        var check = new CilInstruction(CilOpCodes.Ldloc, at);
        var loop = new CilInstruction(CilOpCodes.Ldloc, copy);

        CilInstruction[] prologue =
        [
            new(CilOpCodes.Ldarg, passed),
            new(CilOpCodes.Callvirt, length),
            new(CilOpCodes.Stloc, count),
            new(CilOpCodes.Ldloc, count),
            new(CilOpCodes.Newarr, corlib.String.Type),
            new(CilOpCodes.Stloc, copy),
            new(CilOpCodes.Ldc_I4, 0),
            new(CilOpCodes.Stloc, at),
            new(CilOpCodes.Br, new CilInstructionLabel(check)),
            loop,
            new(CilOpCodes.Ldloc, at),
            new(CilOpCodes.Ldarg, passed),
            new(CilOpCodes.Ldloc, at),
            new(CilOpCodes.Callvirt, element),
            new(CilOpCodes.Stelem_Ref),
            new(CilOpCodes.Ldloc, at),
            new(CilOpCodes.Ldc_I4, 1),
            new(CilOpCodes.Add),
            new(CilOpCodes.Stloc, at),
            check,
            new(CilOpCodes.Ldloc, count),
            new(CilOpCodes.Blt, new CilInstructionLabel(loop)),
            new(CilOpCodes.Ldloc, copy),
            new(CilOpCodes.Starg, passed)
        ];

        instructions.InsertRange(0, prologue);
        instructions.OptimizeMacros();
    }

    private static TypeSpecification StringInterface(ModuleDefinition module, string name)
    {
        var corlib = module.CorLibTypeFactory;
        var listing = new TypeReference(module, corlib.CorLibScope, "System.Collections.Generic", name);

        return new TypeSpecification(new GenericInstanceTypeSignature(listing, false, [corlib.String]));
    }
}
