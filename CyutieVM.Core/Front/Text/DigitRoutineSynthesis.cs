using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Text;

internal sealed class DigitRoutineSynthesis : IInputRewrite
{
    private const string TypeName = "Digits";

    private const string WriteName = nameof(DigitRoutine.WriteMagnitude);

    private const string SignedName = nameof(DigitRoutine.WriteSigned);

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        if (!Wanted(module)) return;

        var source = ModuleDefinition.FromFile(typeof(DigitRoutine).Assembly.Location);
        var template = source.GetAllTypes().First(type => type.Name == nameof(DigitRoutine));
        var wanted = template.Methods
            .Where(method => method.Name == WriteName || method.Name == SignedName)
            .ToArray();

        var result = new MemberCloner(module).Include(wanted).Clone();

        var host = new TypeDefinition(null, TypeName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(host);

        foreach (var method in wanted)
            host.Methods.Add((MethodDefinition)result.GetClonedMember(method));
    }

    public static MethodDefinition? In(IReadOnlyList<MethodDefinition> methods)
    {
        return Named(methods, WriteName);
    }

    public static MethodDefinition? SignedIn(IReadOnlyList<MethodDefinition> methods)
    {
        return Named(methods, SignedName);
    }

    private static MethodDefinition? Named(IReadOnlyList<MethodDefinition> methods, string name)
    {
        foreach (var method in methods)
            if (method.Name == name && method.DeclaringType?.Name == TypeName)
                return method;

        return null;
    }

    private static bool Wanted(ModuleDefinition module)
    {
        var wanted = false;
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            // Recognition reads a slot from the operand and compact forms keep it in the opcode. The body is expanded
            // and then restored.
            body.Instructions.ExpandMacros();
            wanted |= TrackedBuilderSites.AppendsWholeNumber(method);
            body.Instructions.OptimizeMacros();
        }

        return wanted;
    }
}
