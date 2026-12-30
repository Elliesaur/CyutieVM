using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Adds the routine that copies a stored run of cells into an array.</summary>
internal sealed class ArrayLiteralSynthesis : IInputRewrite
{
    private const string TypeName = "Literals";

    private const string PutName = nameof(ArrayLiteralRoutine.PutInto);

    /// <summary>
    ///     Adds the routine to a module when one of its methods has a literal too long to store element by element.
    /// </summary>
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        if (!Wanted(module)) return;

        var source = ModuleDefinition.FromFile(typeof(ArrayLiteralRoutine).Assembly.Location);
        var template = source.GetAllTypes().First(type => type.Name == nameof(ArrayLiteralRoutine));
        var wanted = template.Methods.First(method => method.Name == PutName);

        var result = new MemberCloner(module).Include(wanted).Clone();

        var host = new TypeDefinition(null, TypeName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(host);
        host.Methods.Add((MethodDefinition)result.GetClonedMember(wanted));
    }

    public static MethodDefinition? In(IReadOnlyList<MethodDefinition> methods)
    {
        MethodDefinition? found = null;
        foreach (var method in methods)
            if (method.Name == PutName && method.DeclaringType?.Name == TypeName)
                found = method;

        return found;
    }

    private static bool Wanted(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            IList<CilInstruction> code = body.Instructions;
            for (var at = 0; at < code.Count; at++)
                if (code[at].OpCode.Code == CilCode.Call && RvaFieldInit.IsArrayLiteralInit(code, at))
                    return true;
        }

        return false;
    }
}
