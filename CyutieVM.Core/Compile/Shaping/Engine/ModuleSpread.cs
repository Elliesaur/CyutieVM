using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Spreads every member the runtime does not bind to a type across types chosen for this build.</summary>
internal static class ModuleSpread
{
    private const string Purpose = "module-spread/v1";

    private const int Fewest = 6;

    private const int Most = 240;

    public static void Spread(
        ModuleDefinition module,
        IReadOnlyCollection<TypeDefinition> over,
        string space,
        KeySchedule keys,
        InjectedNameStyle style)
    {
        // The module's own type contains what belongs to no type. Its rows come first in a module. It neither takes
        // members nor moves.
        var global = module.GetModuleType();
        List<TypeDefinition> current = [.. over.SelfAndNested().Where(type => !type.IsInterface
                                                                               && !type.IsEnum
                                                                               && !ReferenceEquals(type, global)
                                                                               && !Watermark.IsWatermarkType(type)
                                                                               && type.GenericParameters.Count == 0)];
        // A moved member can lose access to something such as a nested class of its old type and fault with a method
        // access error. Everything the spread touches is widened first but never past the assembly.
        foreach (var type in over.SelfAndNested()) Widen(type);

        var written = InitializedFields(module);
        List<MethodDefinition> methods = [];
        List<FieldDefinition> fields = [];
        foreach (var type in current)
        {
            // The watermark is found by one whole name. It stays in its type and keeps that type.
            if (Watermark.IsWatermarkType(type)) continue;

            methods.AddRange(type.Methods.Where(method => Moves(type, method)));
            fields.AddRange(type.Fields.Where(
                field => Moves(field) && !written.Contains(field) && !Watermark.IsWatermark(field)));
        }

        if (methods.Count + fields.Count < Fewest) return;

        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, 4)));
        var names = RuntimeRenamer.EmittedNames(keys, "module-spread", style);

        var homes = Homes(module, current[0], space, methods.Count + fields.Count, names, draw);

        foreach (var method in methods)
        {
            Widen(method);
            method.DeclaringType!.Methods.Remove(method);
            homes[draw.Next(homes.Count)].Methods.Add(method);
        }

        foreach (var field in fields)
        {
            Widen(field);
            field.DeclaringType!.Fields.Remove(field);
            homes[draw.Next(homes.Count)].Fields.Add(field);
        }

        // Member and type declaration order has no meaning and is chosen too. Properties and events are ignored because
        // dissolution leaves no semantics rows.
        foreach (var home in homes)
        {
            Reorder(home.Methods, draw);
            Reorder(home.Fields, draw);
        }

        foreach (var type in current)
        {
            Reorder(type.Methods, draw);
            Reorder(type.Fields, draw);
        }

        ReorderBelow(module.TopLevelTypes, global, draw);
    }

    private static HashSet<FieldDefinition> InitializedFields(ModuleDefinition module)
    {
        HashSet<FieldDefinition> written = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.TopLevelTypes.SelfAndNested())
        {
            if (type.GetStaticConstructor()?.CilMethodBody is not { } runs) continue;

            foreach (var instruction in runs.Instructions)
                if (instruction.OpCode.Code is CilCode.Stsfld && instruction.Operand is FieldDefinition field)
                    written.Add(field);
        }

        return written;
    }

    private static List<TypeDefinition> Homes(
        ModuleDefinition module,
        TypeDefinition beside,
        string space,
        int members,
        Func<string> names,
        Random draw)
    {
        List<TypeDefinition> homes = [];
        for (var held = 0; held < members; held += draw.Next(Fewest, Most + 1))
        {
            var home = new TypeDefinition(
                space,
                names(),
                (beside.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NotPublic,
                beside.BaseType);

            module.TopLevelTypes.Add(home);
            homes.Add(home);
        }

        return homes.Count == 0 ? [beside] : homes;
    }

    private static bool Moves(TypeDefinition type, MethodDefinition method)
    {
        return method.IsStatic
               && !method.IsVirtual
               && !method.IsConstructor
               && !method.IsRuntimeSpecialName
               && !method.IsSpecialName
               && method.CilMethodBody is not null
               && type.MethodImplementations.All(held => !ReferenceEquals(held.Body, method));
    }

    private static bool Moves(FieldDefinition field)
    {
        return field.IsStatic && !field.IsLiteral && !field.HasFieldRva;
    }

    private static void Widen(TypeDefinition type)
    {
        if (type.IsNested && !type.IsNestedPublic)
            type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedAssembly;

        foreach (var method in type.Methods) Widen(method);
        foreach (var field in type.Fields) Widen(field);
    }

    private static void Widen(MethodDefinition method)
    {
        if (method.IsPrivate)
            method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;
    }

    private static void Widen(FieldDefinition field)
    {
        if (field.IsPrivate)
            field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;
    }

    private static void ReorderBelow(IList<TypeDefinition> types, TypeDefinition? first, Random draw)
    {
        List<TypeDefinition> below = [.. types.Where(type => !ReferenceEquals(type, first))];
        if (below.Count < 2) return;

        for (var at = below.Count - 1; at > 0; at--)
        {
            var with = draw.Next(at + 1);
            (below[at], below[with]) = (below[with], below[at]);
        }

        types.Clear();
        if (first is not null) types.Add(first);
        foreach (var type in below) types.Add(type);
    }

    private static void Reorder<T>(IList<T> members, Random draw)
        where T : class
    {
        if (members.Count < 2) return;

        var order = members.ToArray();
        for (var at = order.Length - 1; at > 0; at--)
        {
            var with = draw.Next(at + 1);
            (order[at], order[with]) = (order[with], order[at]);
        }

        members.Clear();
        foreach (var member in order) members.Add(member);
    }
}
