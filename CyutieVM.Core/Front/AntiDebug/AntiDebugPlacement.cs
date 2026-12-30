using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>
///     Moves the anti-debug services out of the type they were cloned into and across the engine's types.
/// </summary>
internal sealed class AntiDebugPlacement
{
    private readonly HashSet<MethodDefinition> _moved;

    private AntiDebugPlacement(IReadOnlyList<MethodDefinition> services, HashSet<MethodDefinition> moved)
    {
        Services = services;
        _moved = moved;
    }

    /// <summary>Gets the methods the cloned type declared for the readers to call.</summary>
    public IReadOnlyList<MethodDefinition> Services { get; }

    public static AntiDebugPlacement Place(
        ModuleDefinition module, TypeDefinition cloned, IReadOnlyCollection<TypeDefinition> engine, KeySchedule keys,
        bool traceable, InjectedNameStyle style)
    {
        List<TypeDefinition> homes =
        [
            .. engine.Where(type => !type.IsInterface
                                    && !type.IsValueType
                                    && type.GenericParameters.Count == 0
                                    && !IsDelegate(type))
        ];

        // Prefer types with no static constructor to keep initializers from running at the first read of a service.
        var plain = homes.Where(type => type.GetStaticConstructor() is null).ToList();
        if (plain.Count > 0) homes = plain;

        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey("anti-debug/place/v1", 4)));
        var home = homes.Count == 0 ? module.GetOrCreateModuleType() : homes[draw.Next(homes.Count)];
        List<TypeDefinition> spread = homes.Count == 0 ? [home] : homes;

        foreach (var type in new[] { cloned }.SelfAndNested())
        foreach (var literal in type.Fields.Where(field => field.IsLiteral).ToList())
            type.Fields.Remove(literal);

        List<MethodDefinition> services = [.. cloned.Methods];
        HashSet<MethodDefinition> moved = [.. new[] { cloned }.SelfAndNested().SelectMany(type => type.Methods)];
        List<FieldDefinition> fields = [.. cloned.Fields];
        List<TypeDefinition> nested = [.. cloned.NestedTypes];

        Widen(moved, fields, nested);

        var names = RuntimeRenamer.EmittedNames(keys, "anti-debug-apart", style);
        foreach (var method in services)
        {
            cloned.Methods.Remove(method);
            AddToHome(method, Binds(method) ? home : spread[draw.Next(spread.Count)], names);
        }

        foreach (var field in fields)
        {
            cloned.Fields.Remove(field);
            home.Fields.Add(field);
        }

        foreach (var type in nested)
        {
            cloned.NestedTypes.Remove(type);
            home.NestedTypes.Add(type);
        }

        // Move the nested types first to let a method that leaves one land beside the engine's own methods.
        foreach (var type in nested.SelfAndNested().ToList())
        foreach (var method in type.Methods.ToList())
        {
            if (Binds(method)) continue;

            type.Methods.Remove(method);
            AddToHome(method, spread[draw.Next(spread.Count)], names);
        }

        module.TopLevelTypes.Remove(cloned);
        if (!traceable) Rename(fields, nested, keys, style);

        Separate(home, fields, names);

        return new AntiDebugPlacement(services, moved);
    }

    /// <summary>Determines whether the placement moved a method.</summary>
    public bool Owns(MethodDefinition method)
    {
        return _moved.Contains(method);
    }

    private static void Rename(
        IReadOnlyList<FieldDefinition> fields, IReadOnlyList<TypeDefinition> nested, KeySchedule keys,
        InjectedNameStyle style)
    {
        var inside = nested.SelfAndNested().ToList();
        var count = fields.Count + inside.Count + inside.Sum(type => type.Fields.Count);
        var names = RuntimeRenamer.DrawEmittedNames(keys, count, "anti-debug-parts", style);
        var next = 0;
        foreach (var field in fields) field.Name = names[next++];

        foreach (var type in inside)
        {
            type.Name = names[next++];
            foreach (var field in type.Fields) field.Name = names[next++];
        }
    }

    private static void Widen(
        IReadOnlyCollection<MethodDefinition> methods,
        IReadOnlyList<FieldDefinition> fields,
        IReadOnlyList<TypeDefinition> nested)
    {
        foreach (var method in methods.Where(method => method.IsPrivate && !method.IsSpecialName))
            method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;

        foreach (var field in fields.Where(field => field.IsPrivate))
            field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;

        foreach (var type in nested.SelfAndNested())
        {
            if (type.IsNestedPrivate)
                type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedAssembly;

            foreach (var field in type.Fields.Where(field => field.IsPrivate))
                field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;
        }
    }

    private static bool Binds(MethodDefinition method)
    {
        return !method.IsStatic
               || method.IsVirtual
               || method.IsConstructor
               || method.IsRuntimeSpecialName
               || method.IsSpecialName;
    }

    private static void AddToHome(MethodDefinition method, TypeDefinition home, Func<string> names)
    {
        home.Methods.Add(method);

        while (home.Methods.Any(other => !ReferenceEquals(other, method)
                                         && other.Name == method.Name
                                         && SignatureComparer.Default.Equals(other.Signature, method.Signature)))
            method.Name = names();
    }

    private static void Separate(TypeDefinition home, IReadOnlyList<FieldDefinition> fields, Func<string> names)
    {
        foreach (var field in fields)
            while (home.Fields.Any(other => !ReferenceEquals(other, field) && other.Name == field.Name))
                field.Name = names();
    }

    private static bool IsDelegate(TypeDefinition type)
    {
        return FrameworkTypes.IsDelegateBase(type.BaseType);
    }
}
