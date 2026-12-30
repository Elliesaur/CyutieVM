using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Fallbacks;

namespace CyutieVM.Core.Compile.Erasure;

/// <summary>Deletes virtualized user code from a module's CLR metadata.</summary>
internal static class MetadataEraser
{
    /// <summary>
    ///     Erases virtualized methods and renames fallbacks. A virtualized method kept only to fill an interface slot
    ///     gets a refusing body and is added to <paramref name="refused" />. Returns the rename map.
    /// </summary>
    public static IReadOnlyList<FallbackMethod> Erase(
        ModuleDefinition module,
        IReadOnlyList<MethodDefinition> virtualized,
        IReadOnlyList<MethodDefinition> fallbacks,
        IReadOnlyDictionary<MethodDefinition, string>? reasons = null,
        IReadOnlySet<MethodDefinition>? keep = null,
        IReadOnlySet<MethodDefinition>? preserved = null,
        IReadOnlyList<string>? names = null,
        IReadOnlyList<MethodDefinition>? written = null,
        ISet<MethodDefinition>? refused = null)
    {
        // Renaming has to come before any member reference is resolved by name.
        var renaming = new FallbackRenaming(fallbacks, reasons, preserved, names);

        var retained = new RetainedReferences(renaming);
        foreach (var fallback in fallbacks) retained.WalkRetainedBody(fallback);

        // Members the build wrote after the compile ship as written and what they use is retained.
        foreach (var one in written ?? []) retained.WalkRetainedBody(one);

        // The engine later refers to the framework members that virtualized bodies call. Their type arguments have to
        // survive.
        foreach (var method in virtualized) retained.WalkCrossings(method);

        // Attributes are not walked because pinning their types would keep alive what the dissolution removes.
        // CustomAttributeDissolution removes the rows.

        // Everything is decided before any mutation because removing a method nulls its DeclaringType.
        var plan = new ErasurePlan(module, virtualized, keep, retained, publishes: preserved is { Count: > 0 });
        plan.Resolve();

        List<MethodDefinition> refusing = [.. virtualized.Where(plan.WillRefuse)];
        ApplyRemovals(module, virtualized, plan);
        Refuse(module, refusing);
        foreach (var method in refusing) refused?.Add(method);

        // Runs last to visit only owners that will be written. RuntimeAttributeStripper handles what is injected after
        // Erase.
        CustomAttributeDissolution.Dissolve(module);

        return renaming.RenamedMethods;
    }

    private static void Refuse(ModuleDefinition module, IReadOnlyList<MethodDefinition> refusing)
    {
        if (refusing.Count == 0) return;

        var refusal = module.DefaultImporter.ImportMethod(
            typeof(NotSupportedException).GetConstructor(Type.EmptyTypes)!);
        foreach (var method in refusing)
        {
            var body = new CilMethodBody();
            body.Instructions.Add(CilOpCodes.Newobj, refusal);
            body.Instructions.Add(CilOpCodes.Throw);
            method.CilMethodBody = body;
        }
    }

    private static void ApplyRemovals(
        ModuleDefinition module, IReadOnlyList<MethodDefinition> virtualized, ErasurePlan plan)
    {
        var removal = new List<TypeDefinition>();
        var fieldRemoval = new List<FieldDefinition>();
        foreach (var type in module.GetAllTypes())
        {
            if (plan.IsRemovalCandidate(type))
                removal.Add(type);

            // Fields are removed after the loop because WillRemoveField reads DeclaringType.
            foreach (var field in type.Fields)
                if (plan.WillRemoveField(field))
                    fieldRemoval.Add(field);
        }

        // Properties that lose an accessor are found on the intact module and removed first.
        List<(TypeDefinition Owner, PropertyDefinition Property)> propertyRemoval = [];
        foreach (var type in module.GetAllTypes())
        foreach (var property in type.Properties)
            if ((property.GetMethod is { } getter && (plan.WillRemove(getter) || plan.WillStrip(getter)))
                || (property.SetMethod is { } setter && (plan.WillRemove(setter) || plan.WillStrip(setter))))
                propertyRemoval.Add((type, property));

        foreach (var (owner, property) in propertyRemoval)
            owner.Properties.Remove(property);

        // The same applies to events.
        List<(TypeDefinition Owner, EventDefinition Event)> eventRemoval = [];
        foreach (var type in module.GetAllTypes())
        foreach (var @event in type.Events)
            if (new[] { @event.AddMethod, @event.RemoveMethod, @event.FireMethod }.Any(accessor =>
                    accessor is not null && (plan.WillRemove(accessor) || plan.WillStrip(accessor))))
                eventRemoval.Add((type, @event));

        foreach (var (owner, @event) in eventRemoval)
            owner.Events.Remove(@event);

        StripOwnInterfaces(module, plan);

        foreach (var method in virtualized)
            if (plan.WillRemove(method) && method.DeclaringType is { } owner)
                owner.Methods.Remove(method);

        foreach (var field in fieldRemoval)
        {
            // Removing the field alone would leave the array literal's bytes in the clear.
            if (field.HasFieldRva)
            {
                field.FieldRva = null;
                field.HasFieldRva = false;
            }

            field.DeclaringType?.Fields.Remove(field);
        }

        foreach (var type in removal)
            RemoveType(module, type);

        EmptyInterfaces.Drop(module);
    }

    // Explicit implementations of a removed member are removed too. The interface stays as a marker.
    private static void StripOwnInterfaces(ModuleDefinition module, ErasurePlan plan)
    {
        HashSet<MethodDefinition> gone = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes().Where(type => type.IsInterface))
        foreach (var method in type.Methods.Where(method => plan.WillStrip(method) || plan.WillRemove(method)))
            gone.Add(method);

        if (gone.Count == 0) return;

        foreach (var type in module.GetAllTypes())
            for (var at = type.MethodImplementations.Count - 1; at >= 0; at--)
                if (type.MethodImplementations[at].Declaration is MethodDefinition declared && gone.Contains(declared))
                    type.MethodImplementations.RemoveAt(at);

        foreach (var method in gone.Where(plan.WillStrip)) method.DeclaringType?.Methods.Remove(method);
    }

    private static void RemoveType(ModuleDefinition module, TypeDefinition type)
    {
        if (type.DeclaringType is { } parent)
            parent.NestedTypes.Remove(type);
        else
            module.TopLevelTypes.Remove(type);
    }
}
