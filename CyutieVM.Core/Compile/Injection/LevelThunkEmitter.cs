using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the body through which a host call out of the blob reaches a method at a level.</summary>
internal static class LevelThunkEmitter
{
    public static MethodDefinition Emit(
        ModuleDefinition target,
        TypeDefinition holder,
        InjectedRuntime runtime,
        string name,
        int entryAddress,
        int level,
        int argumentCount,
        bool returnsValue)
    {
        var importer = target.DefaultImporter;
        var corlib = target.CorLibTypeFactory;
        var thunk = new MethodDefinition(
            name,
            MethodAttributes.Assembly | MethodAttributes.Static,
            MethodSignature.CreateStatic(
                corlib.Int64,
                [
                    runtime.Port!.ToTypeSignature(),
                    corlib.Int64.MakeSzArrayType()
                ]));
        holder.Methods.Add(thunk);

        var body = new CilMethodBody();
        thunk.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldc_I4, entryAddress);

        il.Add(CilOpCodes.Ldc_I4, argumentCount);
        il.Add(CilOpCodes.Newarr, importer.ImportType(corlib.Int64.Type));
        for (var i = 0; i < argumentCount; i++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldelem_I8);
            il.Add(CilOpCodes.Stelem_I8);
        }

        il.Add(CilOpCodes.Ldc_I4, level);
        il.Add(CilOpCodes.Call, importer.ImportMethod(runtime.LevelEntryFlat!));

        // A void method returns zero because the signature returns a value.
        if (!returnsValue)
        {
            il.Add(CilOpCodes.Pop);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Conv_I8);
        }

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        il.CalculateOffsets();

        return thunk;
    }
}
