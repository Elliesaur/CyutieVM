using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class ProgramNames
{
    private const string Purpose = "program-names/v1";

    private readonly Dictionary<TypeDefinition, string> _chosenNames = [];
    private readonly HashSet<TypeDefinition> _given = [];
    private readonly byte[] _key;
    private readonly NameGenerator _generator;

    public ProgramNames(KeySchedule keys, InjectedNameStyle style)
    {
        _key = keys.Subkey(Purpose, 32);
        _generator = NameGenerator.For(keys, style);
    }

    public string Of(TypeDefinition type)
    {
        if (!_chosenNames.TryGetValue(type, out var name))
            _chosenNames[type] = name = Draw(type.FullName);

        return name;
    }

    /// <summary>
    ///     Gives a drawn name to each type not yet renamed and to each of its fields. Drops the parameter names of its
    ///     methods. An enum the framework may receive keeps its member names.
    /// </summary>
    public void Rename(IEnumerable<TypeDefinition> renamed)
    {
        List<TypeDefinition> types = [.. renamed.Where(_given.Add)];

        // A nested type's full name contains the name of its parent. Every name is drawn before any is given.
        foreach (var type in types) Of(type);

        var readByFramework = types.FirstOrDefault(type => type.IsEnum)?.DeclaringModule is { } module
            ? EnumsReadByFramework(module)
            : [];
        var rebound = RuntimeRenamer.Rebound(new HashSet<TypeDefinition>(types));
        foreach (var type in types)
        {
            var name = Of(type);
            foreach (var field in type.Fields)
                if (!field.IsRuntimeSpecialName && !(field.IsLiteral && readByFramework.Contains(type)))
                    field.Name = Draw($"{name}::{field.Name}");

            // A method bound to its slot by an implementation row needs no name of its own.
            foreach (var bound in type.MethodImplementations)
                if (bound.Body is MethodDefinition body && body.DeclaringType == type)
                    body.Name = Draw($"{name}::{body.Name}");

            foreach (var parameter in type.Methods.SelectMany(method => method.ParameterDefinitions))
                parameter.Name = null;

            if (type.DeclaringType is null) type.Namespace = RuntimeRenamer.Marker;
            type.Name = name;
        }

        foreach (var (reference, member) in rebound)
            reference.Name = member.Name;
    }

    /// <summary>
    ///     Gives each family of virtual methods of the renamed types a drawn name if no type outside them binds the
    ///     family's name.
    /// </summary>
    public void RenameFamilies(ModuleDefinition module)
    {
        HashSet<IMethodDefOrRef> bodies = [.. _given.SelectMany(type => type.MethodImplementations)
            .Select(bound => bound.Body).OfType<IMethodDefOrRef>()];
        // The runtime implements the methods of a delegate and knows each by its name.
        HashSet<MethodDefinition> virtuals = [.. _given.Where(type => !type.IsDelegate).SelectMany(type => type.Methods)
            .Where(method => method is { IsVirtual: true, IsConstructor: false } && !bodies.Contains(method))];

        // A type fills its slots by name from every type in its lineage. Two methods with one name there form one
        // family. The name alone decides because an implementation of a generic slot has another signature.
        Dictionary<MethodDefinition, MethodDefinition> above = [];
        foreach (var type in module.GetAllTypes())
        {
            var lineage = new[] { type }.Concat(Ancestors(type, module)).OfType<TypeDefinition>();
            foreach (var named in lineage.SelectMany(one => one.Methods).Where(virtuals.Contains)
                         .GroupBy(method => method.Name?.ToString()))
            {
                var first = Root(above, named.First());
                foreach (var method in named.Skip(1))
                    if (Root(above, method) is var root && !ReferenceEquals(root, first))
                        above[root] = first;
            }
        }

        var families = virtuals.GroupBy(method => Root(above, method))
            .Where(family => !family.Any(method => BindsOutside(module, method)))
            .ToList();

        var rebound = RuntimeRenamer.Rebound(_given);
        foreach (var family in families)
        {
            var name = Draw($"{Of(family.Key.DeclaringType!)}::{family.Key.Name}");
            foreach (var method in family) method.Name = name;
        }

        foreach (var (reference, member) in rebound)
            reference.Name = member.Name;
    }

    // A virtual method binds to slots with the same name in base and derived types. A type that declares one and is not
    // renamed binds it. An ancestor that does not resolve binds it too.
    private bool BindsOutside(ModuleDefinition module, MethodDefinition method)
    {
        var type = method.DeclaringType!;
        var name = method.Name;

        return Ancestors(type, module).Any(ancestor => ancestor is null
                                                       || (!_given.Contains(ancestor)
                                                           && ancestor.Methods.Any(other => other.Name == name)))
               || module.GetAllTypes().Any(other => !_given.Contains(other)
                                                    && other.Methods.Any(below => below.Name == name)
                                                    && Ancestors(other, module).Contains(type));
    }

    private static IEnumerable<TypeDefinition?> Ancestors(TypeDefinition type, ModuleDefinition module)
    {
        HashSet<TypeDefinition> seen = [type];
        Stack<TypeDefinition> pending = new([type]);
        while (pending.TryPop(out var next))
        {
            IEnumerable<ITypeDefOrRef?> steps = [next.BaseType, .. next.Interfaces.Select(one => one.Interface)];
            foreach (var step in steps.OfType<ITypeDefOrRef>())
            {
                if (!step.TryResolve(module.RuntimeContext, out var resolved))
                {
                    yield return null;
                    continue;
                }

                if (!seen.Add(resolved)) continue;

                yield return resolved;
                pending.Push(resolved);
            }
        }
    }

    // The framework only reads the member names of an enum where CLR code or host code passes it a value or the enum
    // type.
    private static HashSet<TypeDefinition> EnumsReadByFramework(ModuleDefinition module)
    {
        HashSet<TypeDefinition> readByFramework = [];
        var instructions = module.GetAllTypes().SelectMany(type => type.Methods)
            .SelectMany(method => method.CilMethodBody?.Instructions.AsEnumerable() ?? []);
        foreach (var instruction in instructions)
        foreach (var named in TypesNamedBy(instruction.Operand))
            if (named is { IsEnum: true })
                readByFramework.Add(named);

        return readByFramework;
    }

    private static IEnumerable<TypeDefinition?> TypesNamedBy(object? operand)
    {
        return operand switch
        {
            ITypeDefOrRef type => [OwnDefinitions.FindType(type)],
            MethodSpecification { Signature: { } instance } => instance.TypeArguments.Select(OwnDefinitions.FindType),
            IMethodDescriptor { DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature generic } }
                => generic.TypeArguments.Select(OwnDefinitions.FindType),
            _ => []
        };
    }

    private static MethodDefinition Root(Dictionary<MethodDefinition, MethodDefinition> above, MethodDefinition method)
    {
        while (above.TryGetValue(method, out var next)) method = next;

        return method;
    }

    private string Draw(string original)
    {
        Span<byte> chosen = stackalloc byte[32];
        HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(original), chosen);

        return _generator.Of(BinaryPrimitives.ReadUInt64LittleEndian(chosen));
    }
}
