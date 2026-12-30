using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     The element types of the arrays a program makes, passes on as a list or receives from framework calls.
/// </summary>
internal sealed class AllocatedArrays
{
    private readonly IReadOnlyList<TypeSignature> _elements;
    private readonly bool _anyElement;
    private readonly IReadOnlyList<TypeSignature> _listed;
    private readonly bool _anyListed;
    private readonly IReadOnlyList<TypeSignature> _returned;
    private readonly bool _anyReturned;

    private AllocatedArrays(
        IReadOnlyList<TypeSignature> elements, bool anyElement, IReadOnlyList<TypeSignature> listed, bool anyListed,
        IReadOnlyList<TypeSignature> returned, bool anyReturned)
    {
        _elements = elements;
        _anyElement = anyElement;
        _listed = listed;
        _anyListed = anyListed;
        _returned = returned;
        _anyReturned = anyReturned;
    }

    /// <summary>Gets the set of a program that makes no array.</summary>
    public static AllocatedArrays None { get; } = new([], false, [], false, [], false);

    public static AllocatedArrays Of(ModuleDefinition module)
    {
        var bodies = module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .ToList();

        List<TypeSignature> elements = [];
        var anyElement = false;
        foreach (var instruction in bodies.SelectMany(body => body.Instructions)
                     .Where(instruction => instruction.OpCode.Code == CilCode.Newarr))
        {
            // An unresolved or open element type could be any type.
            if ((instruction.Operand as ITypeDefOrRef)?.ToResolvedSignature() is { } element && !IsOpen(element))
                elements.Add(element);
            else
                anyElement = true;
        }

        List<TypeSignature> listed = [];
        var anyListed = false;
        foreach (var conversion in bodies.Where(ArrayListings.MayHold)
                     .SelectMany(body => ArrayListings.In(LiftedBody.Of(body))))
            if (IsOpen(conversion.Array.BaseType))
                anyListed = true;
            else
                listed.Add(conversion.Array.BaseType);

        // An array a framework call returns is copied into engine memory where a routine copies its element.
        List<TypeSignature> result = [];
        var anyReturned = false;
        foreach (var instruction in bodies.SelectMany(body => body.Instructions))
            if (instruction is
                {
                    OpCode.Code: CilCode.Call or CilCode.Callvirt,
                    Operand: IMethodDescriptor { Signature.ReturnType: { } returned } callee
                }
                && OwnDefinitions.FindMethod(callee) is null
                && returned.InstantiateGenericTypes(GenericContext.FromMethod(callee)) is SzArrayTypeSignature
                {
                    BaseType: var element
                })
                if (IsOpen(element)) anyReturned = true;
                else result.Add(element);

        return new AllocatedArrays(
            [.. elements.Distinct(SignatureComparer.Default)], anyElement,
            [.. listed.Distinct(SignatureComparer.Default)], anyListed,
            [.. result.Distinct(SignatureComparer.Default)], anyReturned);
    }

    public bool MayBeInEngine(TypeSignature element)
    {
        return MayHold(element) || _anyReturned || _returned.Any(returned => MayBeA(returned, element));
    }

    /// <summary>
    ///     Determines whether one of these arrays may be a collection of an element type. A <c>null</c> element means
    ///     any type.
    /// </summary>
    public bool MayHold(TypeSignature? element)
    {
        if (_anyElement) return true;

        return element is null
            ? _elements.Count > 0
            : _elements.Any(allocated => MayBeA(allocated, element));
    }

    /// <summary>
    ///     Determines whether one of these arrays may reach a framework list interface of an element unwrapped.
    /// </summary>
    public bool MayBeListed(TypeSignature element)
    {
        return _anyListed || _listed.Any(listed => MayBeA(listed, element));
    }

    private static bool MayBeA(TypeSignature allocated, TypeSignature element)
    {
        if (SignatureComparer.Default.Equals(allocated, element)) return true;
        if (allocated.IsValueType || element.IsValueType) return false;

        return Variance.MayConvert(allocated, element);
    }

    private static bool IsOpen(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => true,
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(IsOpen),
            TypeSpecificationSignature wrapper => IsOpen(wrapper.BaseType),
            _ => false
        };
    }
}
