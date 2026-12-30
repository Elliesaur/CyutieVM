using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces C#'s read only wrapper for collection expressions with the framework's read only collection. Program
///     struct and class elements get the list itself and a cast can change it.
/// </summary>
internal sealed class ReadOnlyWrapperRewrite : IInputRewrite
{
    private const string WrapperPrefix = "<>z__ReadOnly";
    private const string RoutinesName = "ReadOnlyLists";

    private TypeDefinition? _routines;

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var wrapped = module.GetAllTypes().SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody).OfType<CilMethodBody>()
            .SelectMany(body => body.Instructions)
            .Select(made => (Made: made, Wrapped: Wrapped(made)))
            .Where(site => site.Wrapped is not null)
            .ToList();
        if (wrapped.Count == 0) return;

        var crossing = wrapped.Any(site => FrameworkTuples.IsTuple(site.Wrapped!.Value.Element))
            ? FrameworkTuples.Crossing(module, context.IsLibrary)
            : new HashSet<string>(StringComparer.Ordinal);
        var elements = new OwnedElements(module, crossing);
        foreach (var (made, (kind, element)) in wrapped.Select(site => (site.Made, site.Wrapped!.Value)))
            Rewrite(module, new Site(made, elements.Places(element, ElementRole.View) ? "List" + kind : kind, element));

        DropUnmade(module);
    }

    // Unused wrappers are dropped so that no program type implements their interfaces.
    private static void DropUnmade(ModuleDefinition module)
    {
        foreach (var wrapper in module.TopLevelTypes.Where(type => type.Name?.ToString()
                     .StartsWith(WrapperPrefix, StringComparison.Ordinal) == true).ToList())
        {
            var named = module.GetAllTypes().Where(type => !ReferenceEquals(type, wrapper))
                .SelectMany(type => type.Methods)
                .Select(method => method.CilMethodBody).OfType<CilMethodBody>()
                .SelectMany(body => body.Instructions)
                .Any(instruction => instruction.Operand is IMemberDescriptor { DeclaringType: { } owner }
                                    && owner.ToTypeDefOrRef() is { } declared
                                    && (ReferenceEquals(declared, wrapper)
                                        || declared is TypeSpecification
                                        {
                                            Signature: GenericInstanceTypeSignature { GenericType: var open }
                                        } && ReferenceEquals(open, wrapper)));
            if (!named) module.TopLevelTypes.Remove(wrapper);
        }
    }

    private void Rewrite(ModuleDefinition module, Site site)
    {
        _routines ??= RoutineCloner.Add(module, RoutinesName, typeof(ReadOnlyLists),
            new HashSet<string>(
                [
                    nameof(ReadOnlyLists.OfArray), nameof(ReadOnlyLists.OfList), nameof(ReadOnlyLists.OfOne),
                    nameof(ReadOnlyLists.ListOfArray), nameof(ReadOnlyLists.ListOfList), nameof(ReadOnlyLists.ListOfOne)
                ],
                StringComparer.Ordinal));

        var routine = RoutineCloner.FindMethod(_routines, site.Kind);
        site.Made.Become(CilOpCodes.Call, routine.MakeGenericInstanceMethod([site.Element]));
    }

    private static (string Kind, TypeSignature Element)? Wrapped(CilInstruction instruction)
    {
        if (instruction is not
            {
                OpCode.Code: CilCode.Newobj,
                Operand: IMethodDescriptor
                {
                    DeclaringType: TypeSpecification
                    {
                        Signature: GenericInstanceTypeSignature
                        {
                            GenericType: TypeDefinition { Name: { } name }, TypeArguments: [var element]
                        }
                    },
                    Signature.ParameterTypes: [var taken]
                }
            }
            || !name.ToString().StartsWith(WrapperPrefix, StringComparison.Ordinal))
            return null;

        return taken switch
        {
            SzArrayTypeSignature => (nameof(ReadOnlyLists.OfArray), element),
            GenericInstanceTypeSignature list when list.GenericType.IsTypeOf("System.Collections.Generic", "List`1")
                => (nameof(ReadOnlyLists.OfList), element),
            GenericParameterSignature => (nameof(ReadOnlyLists.OfOne), element),
            _ => null
        };
    }

    internal sealed record Site(CilInstruction Made, string Kind, TypeSignature Element);
}
