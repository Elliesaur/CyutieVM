using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the body that a host call into a variant enters.</summary>
internal static class VariantEntryEmitter
{
    public static void Rewrite(
        ModuleDefinition target, MethodDefinition made,
        FieldDefinition boundary, FieldDefinition state, FieldDefinition file, FieldDefinition registers,
        IMethodDescriptor set, IMethodDescriptor argument, IMethodDescriptor run)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var entry = made.Parameters[0];
        var arguments = made.Parameters[1];

        var at = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(at);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, boundary);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, state);
        il.Add(CilOpCodes.Ldfld, registers);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, file);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Callvirt, argument);
        il.Add(CilOpCodes.Ldarg, arguments);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldelem_I8);
        il.Add(CilOpCodes.Callvirt, set);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldarg, arguments);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, top.CreateLabel());

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, state);
        il.Add(CilOpCodes.Ldarg, entry);
        il.Add(CilOpCodes.Call, run);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }
}
