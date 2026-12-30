using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     Wraps an engine array of references in a module list where it is converted to a framework list interface.
/// </summary>
internal sealed class ArrayListingRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        // Unselected code runs on the CLR and never has an engine array.
        var module = context.Module;
        var bodies = module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .Where(method => !context.Unselected.Contains(method))
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .Where(ArrayListings.MayHold)
            .ToList();

        var listings = new Listings(module);
        foreach (var body in bodies)
        {
            var lifted = LiftedBody.Of(body);
            var wrapped = ArrayListings.In(lifted).Where(conversion => IsWrapped(lifted.Stack, conversion)).ToList();
            foreach (var conversion in wrapped)
                body.Instructions.Insert(body.Instructions.IndexOf(conversion.Producer) + 1,
                    new CilInstruction(CilOpCodes.Call, listings.Of(conversion.Element)));

            if (wrapped.Count > 0) body.Instructions.CalculateOffsets();
        }

        listings.Release();
    }

    // Covariant lists of a base type are left for the lowering to refuse or copy.
    private static bool IsWrapped(StackProducers stack, ArrayListings.Conversion conversion)
    {
        var element = conversion.Array.BaseType;

        return !element.NamesGenericParameter()
               && SignatureComparer.Default.Equals(element, conversion.Element)
               && (conversion.Producer.OpCode.Code == CilCode.Dup
                   ? stack.TakesSoleUpperCopy(conversion.Consumer, conversion.Depth)
                   : stack.Consumers(conversion.Producer) is [_]);
    }

    // All specializations are cloned from one open copy of the list template. The module drops that copy when done.
    private sealed class Listings
    {
        private readonly ModuleDefinition _module;
        private readonly Dictionary<TypeSignature, MethodDefinition> _made = new(SignatureComparer.Default);
        private TypeDefinition? _open;

        internal Listings(ModuleDefinition module)
        {
            _module = module;
        }

        internal MethodDefinition Of(TypeSignature element)
        {
            if (_made.TryGetValue(element, out var known)) return known;

            _open ??= TemplateCloner.Clone(_module, [typeof(CustomArrayListing<>)])[0];
            var listing = GenericTypeSpecializer.Specialize(new Instantiation(_open, [element]));
            listing.Name = $"{_open.Name?.ToString().Split('`')[0]}_{_made.Count}";
            _module.TopLevelTypes.Add(listing);
            if (listing.MetadataToken.Rid == 0) _module.TokenAllocator.AssignNextAvailableToken(listing);

            var of = listing.Methods.First(method => method.Name == nameof(CustomArrayListing<object>.Of));
            _made[element] = of;

            return of;
        }

        internal void Release()
        {
            if (_open is not null) _module.TopLevelTypes.Remove(_open);
        }
    }
}
