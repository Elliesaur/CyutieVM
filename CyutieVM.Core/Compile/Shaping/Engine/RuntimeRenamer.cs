using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeRenamer : IProtectionStage
{
    /// <summary>The marker in the names of the injected namespace and of the stub's two members.</summary>
    public const string Marker = "cyutie~";

    private const string NamePurpose = "runtime-names/v1";

    /// <summary>
    ///     Determines whether every build writes a name the same way. No naming pass changes such a name.
    /// </summary>
    internal static bool IsStableName(string? name)
    {
        return name is not null && name.StartsWith(Marker, StringComparison.Ordinal);
    }

    private const string ShapePurpose = "injected-shape/v1";

    private const string EmittedPurpose = "emitted-members/v1";

    public string Name => "renamer";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Rename(injected, shaping.Keys, shaping.Style);
        return injected;
    }

    public static (string Namespace, string StubType, string StubMethod) DrawShape(
        KeySchedule keys, InjectedNameStyle style)
    {
        var names = new NameDraw(keys.Subkey(ShapePurpose, 32), false, NameGenerator.For(keys, style));
        return (Marker, names.Next(), names.Next());
    }

    public static IReadOnlyList<string> DrawEmittedNames(
        KeySchedule keys, int count, string kind, InjectedNameStyle style)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "A draw cannot be negative.");

        var names = new NameDraw(keys.Subkey($"{EmittedPurpose}/{kind}", 32), false, NameGenerator.For(keys, style));
        var chosen = new string[count];
        for (var i = 0; i < count; i++)
            chosen[i] = names.Next();

        return chosen;
    }

    public static Func<string> EmittedNames(KeySchedule keys, string kind, InjectedNameStyle style)
    {
        var names = new NameDraw(keys.Subkey($"{EmittedPurpose}/{kind}", 32), false, NameGenerator.For(keys, style));

        return names.Next;
    }

    public static void Rename(
        IReadOnlyList<TypeDefinition> injected,
        KeySchedule keys,
        InjectedNameStyle style = InjectedNameStyle.Chosen)
    {
        var names = new NameDraw(
            keys.Subkey(NamePurpose, 32), style == InjectedNameStyle.Traceable, NameGenerator.For(keys, style));
        var art = style == InjectedNameStyle.Art;
        var types = injected.SelfAndNested().ToList();
        var inside = new HashSet<TypeDefinition>(types);

        // A member on an instantiation of its declaring type is referenced by name. References are paired with
        // definitions before renaming and rewritten after.
        var rebound = Rebound(inside);

        // Virtual members bind by name and each family gets one name. Families are sorted to make the result
        // independent of walk order.
        var families = new SortedDictionary<string, List<MethodDefinition>>(StringComparer.Ordinal);
        foreach (var type in types)
        foreach (var method in type.Methods)
        {
            if (!method.IsVirtual || !IsRenameable(method))
                continue;

            var key = $"{method.Name}|{method.Signature}";
            (families.TryGetValue(key, out var family) ? family : families[key] = []).Add(method);
        }

        // A decompiler sorts each list and shows it in order. The types get one picture and the fields and methods of
        // each type get their own.
        var typeNames = art ? NameArt.Draw(types.Count) : null;

        for (var at = 0; at < types.Count; at++)
        {
            var type = types[at];
            if (!IsStableName(type.Name?.ToString()))
                type.Name = art ? typeNames![at] : names.Next(type.Name?.ToString());

            var fieldNames = art ? NameArt.Draw(type.Fields.Count) : null;
            for (var field = 0; field < type.Fields.Count; field++)
            {
                if (IsStableName(type.Fields[field].Name?.ToString())) continue;

                type.Fields[field].Name = art
                    ? fieldNames![field]
                    : names.Next(type.Fields[field].Name?.ToString());
            }

            var renameable = type.Methods
                .Where(method => !method.IsVirtual && IsRenameable(method))
                .ToList();
            var methodNames = art ? NameArt.Draw(renameable.Count) : null;
            for (var method = 0; method < renameable.Count; method++)
                renameable[method].Name = art
                    ? methodNames![method]
                    : names.Next(renameable[method].Name?.ToString());

            // A property or event row left with its name would still describe its accessors.
            var propertyNames = art ? NameArt.Draw(type.Properties.Count) : null;
            for (var property = 0; property < type.Properties.Count; property++)
                type.Properties[property].Name = art
                    ? propertyNames![property]
                    : names.Next(type.Properties[property].Name?.ToString());

            var eventNames = art ? NameArt.Draw(type.Events.Count) : null;
            for (var raised = 0; raised < type.Events.Count; raised++)
                type.Events[raised].Name = art
                    ? eventNames![raised]
                    : names.Next(type.Events[raised].Name?.ToString());
        }

        // A family name is shared by several types and fits no single type's picture. Families draw their own.
        var bound = families.Values.Where(family => BindsInside(family, inside)).ToList();
        var familyNames = art ? NameArt.Draw(bound.Count) : null;
        for (var at = 0; at < bound.Count; at++)
        {
            var chosen = art ? familyNames![at] : names.Next(bound[at][0].Name?.ToString());
            foreach (var method in bound[at])
                method.Name = chosen;
        }

        foreach (var (reference, member) in rebound)
            reference.Name = member.Name;
    }

    public static IReadOnlyList<(MemberReference Reference, IMemberDefinition Member)> Rebound(
        IReadOnlySet<TypeDefinition> inside)
    {
        var module = inside.FirstOrDefault()?.DeclaringModule;
        if (module is null) return [];

        var comparer = new SignatureComparer();
        var seen = new HashSet<MemberReference>();
        List<(MemberReference, IMemberDefinition)> paired = [];
        foreach (var type in module.GetAllTypes())
        {
            // An implementation row refers to the slot it fills the way an instruction refers to what it calls.
            var operands = type.MethodImplementations.Select(bound => (object?)bound.Declaration)
                .Concat(type.Methods.SelectMany(method =>
                    method.CilMethodBody?.Instructions.Select(instruction => instruction.Operand) ?? []));
            foreach (var operand in operands)
            {
                var reference = operand switch
                {
                    MemberReference named => named,
                    MethodSpecification { Method: MemberReference named } => named,
                    _ => null
                };

                if (reference is null || !seen.Add(reference)) continue;
                if (FindMember(reference, inside, comparer) is { } member) paired.Add((reference, member));
            }
        }

        return paired;
    }

    private static IMemberDefinition? FindMember(
        MemberReference reference, IReadOnlySet<TypeDefinition> inside, SignatureComparer comparer)
    {
        if (OwnDefinitions.FindType(reference.DeclaringType)
            is not { } declaring) return null;
        if (!inside.Contains(declaring) || reference.Name is not { } name) return null;

        switch (reference.Signature)
        {
            case MethodSignature method:
                foreach (var candidate in declaring.Methods)
                    if (candidate.Name == name && candidate.Signature is { } signature
                                               && comparer.Equals(signature, method))
                        return candidate;

                return null;

            case FieldSignature field:
                foreach (var candidate in declaring.Fields)
                    if (candidate.Name == name && candidate.Signature is { } signature
                                               && comparer.Equals(signature, field))
                        return candidate;

                return null;

            default:
                return null;
        }
    }

    private static bool IsRenameable(MethodDefinition method)
    {
        return !method.IsConstructor
               && !method.IsRuntimeSpecialName
               && (method.ImplAttributes & MethodImplAttributes.CodeTypeMask)
               != MethodImplAttributes.Runtime;
    }

    private static bool BindsInside(List<MethodDefinition> family, IReadOnlySet<TypeDefinition> inside)
    {
        foreach (var member in family)
        foreach (var other in family)
        {
            if (ReferenceEquals(member, other))
                continue;

            if (InheritsWithin(other.DeclaringType, member.DeclaringType, inside))
                return true;
        }

        return false;
    }

    private static bool InheritsWithin(
        TypeDefinition? derived, TypeDefinition? ancestor, IReadOnlySet<TypeDefinition> inside)
    {
        if (derived is null || ancestor is null)
            return false;

        var seen = new HashSet<TypeDefinition>();
        var pending = new Queue<TypeDefinition>();
        pending.Enqueue(derived);

        while (pending.Count > 0)
        {
            var type = pending.Dequeue();
            if (!seen.Add(type))
                continue;

            if (ReferenceEquals(type, ancestor))
                return !ReferenceEquals(type, derived);

            foreach (var step in Ancestors(type))
                if (step is TypeDefinition definition && inside.Contains(definition))
                    pending.Enqueue(definition);
        }

        return false;
    }

    private static IEnumerable<ITypeDefOrRef> Ancestors(TypeDefinition? type)
    {
        if (type is null) yield break;

        if (type.BaseType is { } baseType)
            yield return baseType;

        foreach (var implemented in type.Interfaces)
            if (implemented.Interface is { } contract)
                yield return contract;
    }

    private sealed class NameDraw
    {
        private readonly byte[] _key;
        private readonly bool _traceable;
        private readonly NameGenerator _nameGenerator;
        private int _count;

        internal NameDraw(byte[] key, bool traceable, NameGenerator generator)
        {
            _key = key;
            _traceable = traceable;
            _nameGenerator = generator;
        }

        internal string Next(string? original)
        {
            if (!_traceable || original is not { Length: > 0 }) return Next();

            return original + "_" + _count++.ToString(CultureInfo.InvariantCulture);
        }

        internal string Next()
        {
            Span<byte> counter = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(counter, _count++);

            Span<byte> chosen = stackalloc byte[32];
            HMACSHA256.HashData(_key, counter, chosen);

            return _nameGenerator.Of(BinaryPrimitives.ReadUInt64LittleEndian(chosen));
        }
    }
}
