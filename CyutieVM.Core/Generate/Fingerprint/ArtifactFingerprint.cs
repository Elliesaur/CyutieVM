using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Fingerprint;

/// <summary>
/// Reads the structural measures used to compare two artifacts without running
/// either.
/// </summary>
internal sealed class ArtifactFingerprint
{
    private const string Own = "module";

    private const int IdentityWidth = 8;

    private readonly Dictionary<TypeDefinition, string> _identities = [];
    private readonly IReadOnlyList<TypeDefinition> _types;

    private ArtifactFingerprint(IReadOnlyList<TypeDefinition> types)
    {
        _types = types;

        foreach (var type in types)
            _identities[type] = $"{Own}#{Digest(ShapeOf(type))}";
    }

    public static FingerprintReport Of(string assemblyPath)
    {
        var module = ModuleDefinition.FromFile(assemblyPath);
        var read = new ArtifactFingerprint(module.GetAllTypes().ToArray());

        return new FingerprintReport(
            assemblyPath,
            new Dictionary<string, string>
            {
                [FingerprintReport.TypeGraph] = read.ReadTypeGraph(),
                [FingerprintReport.MethodSignatures] = read.ReadMethodSignatures(),
                [FingerprintReport.StateFieldLayout] = read.ReadStateFieldLayout(),
                [FingerprintReport.DispatchForm] = read.ReadDispatchForm(),
                [FingerprintReport.InstructionEncoding] = read.ReadInstructionEncoding()
            });
    }

    private static string Tally(IEnumerable<string> entries)
    {
        var counted = entries
            .GroupBy(entry => entry, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => $"{group.Count().ToString(CultureInfo.InvariantCulture)} * {group.Key}")
            .ToArray();

        return counted.Length == 0 ? FingerprintReport.Absent : string.Join("\n", counted);
    }

    private static string ShapeOf(TypeDefinition type)
    {
        var arities = type.Methods
            .Select(method => method.Parameters.Count)
            .Order()
            .Select(count => count.ToString(CultureInfo.InvariantCulture));

        var interfaces = type.Interfaces
            .Select(implemented => Forced(implemented.Interface))
            .Order(StringComparer.Ordinal)
            .ToArray();

        return $"base={Forced(type.BaseType)};"
            + $"iface={(interfaces.Length == 0 ? FingerprintReport.Absent : string.Join("+", interfaces))};"
            + $"f={type.Fields.Count};p={type.Properties.Count};e={type.Events.Count};"
            + $"n={type.NestedTypes.Count};m={string.Join(",", arities)}";
    }

    private static string Forced(ITypeDefOrRef? type)
    {
        return type switch
        {
            null => "?",
            TypeReference reference => reference.FullName,
            TypeSpecification => "spec",
            _ => Own
        };
    }

    private static IEnumerable<CilMethodBody> Bodies(IEnumerable<TypeDefinition> types)
    {
        return types
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>();
    }

    private static bool Shifts(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Shr or CilCode.Shr_Un;
    }

    private static bool Constant(CilInstruction instruction, out long value)
    {
        if (instruction.IsLdcI4())
        {
            value = instruction.GetLdcI4Constant();

            return true;
        }

        if (instruction.OpCode.Code == CilCode.Ldc_I8 && instruction.Operand is long wide)
        {
            value = wide;

            return true;
        }

        value = 0;

        return false;
    }

    private static string Digest(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..IdentityWidth];
    }

    private string ReadTypeGraph()
    {
        return Tally(_types.Select(ShapeOf));
    }

    private string ReadMethodSignatures()
    {
        var entries = new List<string>();

        foreach (var method in _types.SelectMany(type => type.Methods))
        {
            if (method.Signature is not { } signature)
            {
                entries.Add("unsigned");

                continue;
            }

            var parameters = signature.ParameterTypes.Select(Render);

            entries.Add(
                $"{(signature.HasThis ? "instance" : "static")} "
                + $"{Render(signature.ReturnType)}({string.Join(",", parameters)}) "
                + $"g{method.GenericParameters.Count}");
        }

        return Tally(entries);
    }

    private string ReadStateFieldLayout()
    {
        var entries = new List<string>();

        foreach (var type in _types)
        {
            if (type.Fields.Count == 0) continue;

            var fields = type.Fields
                .Select(field =>
                    $"{(field.IsStatic ? "static " : string.Empty)}{Render(field.Signature?.FieldType)}")
                .Order(StringComparer.Ordinal);

            entries.Add(string.Join("|", fields));
        }

        return Tally(entries);
    }

    private string ReadDispatchForm()
    {
        var entries = new List<string>();

        foreach (var body in Bodies(_types))
        foreach (var instruction in body.Instructions)
            switch (instruction.OpCode.Code)
            {
                case CilCode.Switch when instruction.Operand is IList<ICilLabel> table:
                    entries.Add($"arms={table.Count.ToString(CultureInfo.InvariantCulture)}");

                    break;

                case CilCode.Ldftn:
                case CilCode.Ldvirtftn:
                    entries.Add("pointer");

                    break;

                case CilCode.Calli:
                    entries.Add("indirect");

                    break;
            }

        return Tally(entries);
    }

    private string ReadInstructionEncoding()
    {
        var entries = new List<string>();

        foreach (var body in Bodies(_types))
        {
            var instructions = body.Instructions;

            for (var index = 0; index < instructions.Count; index++)
            {
                if (instructions[index].OpCode.Code != CilCode.And) continue;
                if (index < 1 || !Constant(instructions[index - 1], out var mask)) continue;

                entries.Add(
                    $"{Position(instructions, index)}:"
                    + ((ulong)mask).ToString("X", CultureInfo.InvariantCulture));
            }
        }

        return Tally(entries);
    }

    private static string Position(CilInstructionCollection instructions, int index)
    {
        if (index >= 2 && Shifts(instructions[index - 2]))
            return index >= 3 && Constant(instructions[index - 3], out var before)
                ? before.ToString(CultureInfo.InvariantCulture)
                : "derived";

        if (index + 2 < instructions.Count && Shifts(instructions[index + 2]))
            return Constant(instructions[index + 1], out var after)
                ? after.ToString(CultureInfo.InvariantCulture)
                : "derived";

        return "unshifted";
    }

    private string Render(ITypeDefOrRef? type)
    {
        return type switch
        {
            null => "?",
            TypeDefinition declared => _identities.TryGetValue(declared, out var identity) ? identity : Own,
            TypeSpecification specification => Render(specification.Signature),
            _ => type.FullName
        };
    }

    private string Render(TypeSignature? signature)
    {
        switch (signature)
        {
            case null:
                return "?";
            case CorLibTypeSignature corlib:
                return corlib.FullName;
            case SzArrayTypeSignature array:
                return Render(array.BaseType) + "[]";
            case ArrayTypeSignature ranked:
                return Render(ranked.BaseType) + "[" + new string(',', Math.Max(ranked.Dimensions.Count - 1, 0)) + "]";
            case ByReferenceTypeSignature reference:
                return Render(reference.BaseType) + "&";
            case PointerTypeSignature pointer:
                return Render(pointer.BaseType) + "*";
            case PinnedTypeSignature pinned:
                return Render(pinned.BaseType) + " pinned";
            case GenericInstanceTypeSignature instance:
                return Render(instance.GenericType)
                    + "<" + string.Join(",", instance.TypeArguments.Select(Render)) + ">";
            case GenericParameterSignature parameter:
                return "!" + parameter.Index.ToString(CultureInfo.InvariantCulture);
            case TypeDefOrRefSignature named:
                return Render(named.Type);
            case FunctionPointerTypeSignature:
                return "pointer()";
            default:
                return signature.ElementType.ToString();
        }
    }
}
