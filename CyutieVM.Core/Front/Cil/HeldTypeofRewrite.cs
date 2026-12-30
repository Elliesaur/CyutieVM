using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites each <c>typeof</c> of a program enum or host held class that reaches the framework into the host's
///     type.
/// </summary>
internal sealed class HeldTypeofRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var held = context.HeldTypes;
        if (held.IsEmpty) return;

        var module = context.Module;
        Dictionary<TypeDefinition, MethodDefinition> shims = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes().Where(type => !HostShims.IsHolder(type)).ToList())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            for (var at = 0; at + 1 < code.Count; at++)
            {
                if (TypeofHostRewrite.TypeofType(code, at) is not TypeDefinition named
                    || !(named.IsEnum || held.ContainsClass(named)) || TypeofHostRewrite.IsCompared(code, at))
                    continue;

                if (!shims.TryGetValue(named, out var shim))
                {
                    shim = TypeofShim(module, context.Shims, named);
                    shims[named] = shim;
                }

                // The token instruction is reused for the call to keep branches to it valid.
                code[at].ReplaceWith(CilOpCodes.Call, shim);
                code[at + 1].ReplaceWithNop();
            }
        }
    }

    private static MethodDefinition TypeofShim(ModuleDefinition module, HostShims shims, TypeDefinition named)
    {
        var importer = module.DefaultImporter;
        var typeSignature = importer.ImportTypeSignature(typeof(Type));
        var shim = shims.Add("Typeof", MethodSignature.CreateStatic(typeSignature),
            $"typeof({named.FullName}) is passed to the framework and the framework reads the host's own type of it");

        var fromHandle = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))
            ?? throw new InvalidOperationException("Type.GetTypeFromHandle was not found."));
        var il = shim.CilMethodBody!.Instructions;
        il.Add(CilOpCodes.Ldtoken, named);
        il.Add(CilOpCodes.Call, fromHandle);
        il.Add(CilOpCodes.Ret);

        return shim;
    }
}
