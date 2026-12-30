using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Injection;

internal static class EntryWrapperEmitter
{
    private static int EntryArgumentRegisters => RegisterLayout.Canonical.EntryArgumentCapacity;

    public static bool CanWrap(MethodDefinition method)
    {
        if (!method.IsStatic || method.IsConstructor) return false;
        if (method.GenericParameters.Count > 0) return false;
        if (method.DeclaringType?.GenericParameters.Count > 0) return false;
        if (method.Signature is not { } signature) return false;
        if (signature.ParameterTypes.Count > EntryArgumentRegisters) return false;
        if (!CanMarshal(signature.ReturnType)) return false;

        foreach (var parameter in signature.ParameterTypes)
            if (!CanMarshal(parameter))
                return false;

        return true;
    }

    public static void Rewrite(
        ModuleDefinition target,
        MethodDefinition method,
        InjectedRuntime runtime,
        int entryAddress,
        IMethodDescriptor typeFromHandle,
        int level)
    {
        if (!CanWrap(method))
            throw new NotSupportedException(
                $"{method.FullName} must keep its body because no wrapper can be written for its shape.");

        var importer = target.DefaultImporter;
        var signature = method.Signature!;
        var corlib = target.CorLibTypeFactory;

        var body = new CilMethodBody();
        method.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldc_I4, entryAddress);

        // The declared types go in a second array because a boxed long does not show whether the callee declared int or
        // long.
        var count = signature.ParameterTypes.Count;
        il.Add(CilOpCodes.Ldc_I4, count);
        il.Add(CilOpCodes.Newarr, corlib.Object.Type);
        for (var i = 0; i < count; i++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldarg, method.Parameters[i]);
            if (signature.ParameterTypes[i].IsValueType)
                il.Add(CilOpCodes.Box, importer.ImportType(signature.ParameterTypes[i].ToTypeDefOrRef()));
            il.Add(CilOpCodes.Stelem_Ref);
        }

        var typeType = importer.ImportType(typeof(Type));
        il.Add(CilOpCodes.Ldc_I4, count);
        il.Add(CilOpCodes.Newarr, typeType);
        for (var i = 0; i < count; i++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, i);
            il.Add(CilOpCodes.Ldtoken, importer.ImportType(signature.ParameterTypes[i].ToTypeDefOrRef()));
            il.Add(CilOpCodes.Call, typeFromHandle);
            il.Add(CilOpCodes.Stelem_Ref);
        }

        il.Add(CilOpCodes.Ldtoken, importer.ImportType(signature.ReturnType.ToTypeDefOrRef()));
        il.Add(CilOpCodes.Call, typeFromHandle);

        if (level > 0)
        {
            il.Add(CilOpCodes.Ldc_I4, level);
            il.Add(CilOpCodes.Call, importer.ImportMethod(runtime.LevelEntry!));
        }
        else
        {
            il.Add(CilOpCodes.Call, importer.ImportMethod(runtime.VariantEnterHost!));
        }

        // The entry returns a result even for a void method.
        if (signature.ReturnType.IsVoid())
            il.Add(CilOpCodes.Pop);
        else
            il.Add(CilOpCodes.Unbox_Any, importer.ImportType(signature.ReturnType.ToTypeDefOrRef()));

        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
        il.OptimizeMacros();
    }

    private static bool CanMarshal(TypeSignature? type)
    {
        return type is not null
               && type is not ByReferenceTypeSignature
               && type is not PointerTypeSignature
               && type is not GenericParameterSignature;
    }
}
