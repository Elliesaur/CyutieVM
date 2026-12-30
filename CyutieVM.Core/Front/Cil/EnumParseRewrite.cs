using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces <c>Enum.Parse</c> and <c>Enum.TryParse</c> over the program's enums with a routine of its own. The host
///     does not know renamed names.
/// </summary>
internal sealed class EnumParseRewrite : IInputRewrite
{
    private const string HolderName = "EnumText";

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        List<(CilMethodBody Body, CilInstruction Call, TypeDefinition Parsed)> sites = [];
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body)
                foreach (var instruction in body.Instructions)
                    if (ParsedEnum(instruction) is { } parsed)
                        sites.Add((body, instruction, parsed));

        if (sites.Count == 0) return;

        var host = RoutineCloner.Add(module, HolderName, typeof(EnumRoutines),
            new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(EnumRoutines.Parse), nameof(EnumRoutines.TryParse), "Read", "Number"
            });
        var parse = RoutineCloner.FindMethod(host, nameof(EnumRoutines.Parse));
        var tryParse = RoutineCloner.FindMethod(host, nameof(EnumRoutines.TryParse));
        var tables = Tables(module, host, sites.Select(site => site.Parsed).Distinct());

        foreach (var (body, call, parsed) in sites)
        {
            var callee = (IMethodDescriptor)call.Operand!;
            var given = callee.Signature!.ParameterTypes.Count;
            if (callee.Name == nameof(Enum.Parse))
                ReplaceCall(body, call,
                [
                    .. Arguments(parsed, tables[parsed], given, true),
                    new CilInstruction(CilOpCodes.Call, parse),
                    Narrowing(parsed)
                ]);
            else
                ReplaceTryParse(module, body, call, parsed, tables[parsed], given - 1, tryParse);
        }

        foreach (var body in sites.Select(site => site.Body).Distinct()) body.Instructions.CalculateOffsets();
    }

    // TryParse writes through the address of a local. The routine returns a long that is stored there after the call.
    private static void ReplaceTryParse(
        ModuleDefinition module, CilMethodBody body, CilInstruction call, TypeDefinition parsed, Table table, int given,
        MethodDefinition routine)
    {
        if (LiftedBody.Of(body).Stack.Find(call, 0) is not
            { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S, Operand: CilLocalVariable result } address)
            return;

        var read = body.Declare(new CilLocalVariable(module.CorLibTypeFactory.Int64));
        address.Become(CilOpCodes.Nop, null);
        ReplaceCall(body, call,
        [
            .. Arguments(parsed, table, given, false),
            new CilInstruction(CilOpCodes.Ldloca, read),
            new CilInstruction(CilOpCodes.Call, routine),
            new CilInstruction(CilOpCodes.Ldloc, read),
            Narrowing(parsed),
            new CilInstruction(CilOpCodes.Stloc, result)
        ]);
    }

    // The call instruction is reused as the first replacement to keep branches to it valid.
    private static void ReplaceCall(CilMethodBody body, CilInstruction call, IReadOnlyList<CilInstruction> replacement)
    {
        call.Become(replacement[0].OpCode, replacement[0].Operand);
        body.Instructions.InsertRange(body.Instructions.IndexOf(call) + 1, replacement.Skip(1));
    }

    // The holder's initializer makes each enum's name and value arrays once.
    private static Dictionary<TypeDefinition, Table> Tables(
        ModuleDefinition module, TypeDefinition host, IEnumerable<TypeDefinition> parsed)
    {
        var corlib = module.CorLibTypeFactory;
        var initializer = new MethodDefinition(
            ".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig
            | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateStatic(corlib.Void));
        var body = new CilMethodBody();
        initializer.CilMethodBody = body;

        Dictionary<TypeDefinition, Table> tables = new(ReferenceEqualityComparer.Instance);
        foreach (var one in parsed)
        {
            var members = EnumMembersRewrite.MembersOf(one);
            var table = new Table(
                Field(host, $"Names{tables.Count}", corlib.String),
                Field(host, $"Folded{tables.Count}", corlib.String),
                Field(host, $"Values{tables.Count}", corlib.Int64));

            body.Instructions.AddRange(ArrayOf(corlib.String.Type,
                members.Select(member => new CilInstruction(CilOpCodes.Ldstr, member.Name!.Value))));
            body.Instructions.Add(CilOpCodes.Stsfld, table.Names);
            body.Instructions.AddRange(ArrayOf(corlib.String.Type,
                members.Select(member => new CilInstruction(CilOpCodes.Ldstr, member.Name!.Value.ToUpperInvariant()))));
            body.Instructions.Add(CilOpCodes.Stsfld, table.Folded);
            body.Instructions.AddRange(ArrayOf(corlib.Int64.Type,
                members.Select(member => new CilInstruction(CilOpCodes.Ldc_I8, EnumMembersRewrite.Bits(member)))));
            body.Instructions.Add(CilOpCodes.Stsfld, table.Values);
            tables[one] = table;
        }

        body.Instructions.Add(CilOpCodes.Ret);
        host.Methods.Add(initializer);

        return tables;
    }

    private static FieldDefinition Field(TypeDefinition host, string name, TypeSignature element)
    {
        var field = new FieldDefinition(
            name, FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly,
            new SzArrayTypeSignature(element));
        host.Fields.Add(field);

        return field;
    }

    // The arguments after the text are a case flag if the call has none, the names and values, the underlying type's
    // range and any overflow to raise past it.
    private static IEnumerable<CilInstruction> Arguments(TypeDefinition parsed, Table table, int given, bool raises)
    {
        var (minimum, maximum, overflow) = RangeOf(parsed);

        if (given == 1) yield return CilInstruction.CreateLdcI4(0);

        yield return new CilInstruction(CilOpCodes.Ldsfld, table.Names);
        yield return new CilInstruction(CilOpCodes.Ldsfld, table.Folded);
        yield return new CilInstruction(CilOpCodes.Ldsfld, table.Values);
        yield return new CilInstruction(CilOpCodes.Ldc_I8, minimum);
        yield return new CilInstruction(CilOpCodes.Ldc_I8, maximum);
        if (raises) yield return new CilInstruction(CilOpCodes.Ldstr, overflow);
    }

    private static IEnumerable<CilInstruction> ArrayOf(ITypeDefOrRef element, IEnumerable<CilInstruction> items)
    {
        var loads = items.ToList();
        yield return CilInstruction.CreateLdcI4(loads.Count);
        yield return new CilInstruction(CilOpCodes.Newarr, element);
        for (var at = 0; at < loads.Count; at++)
        {
            yield return new CilInstruction(CilOpCodes.Dup);
            yield return CilInstruction.CreateLdcI4(at);
            yield return loads[at];
            yield return new CilInstruction(CilOpCodes.Stelem, element);
        }
    }

    private static (long Minimum, long Maximum, string Overflow) RangeOf(TypeDefinition parsed)
    {
        const string past = "Value was either too large or too small for ";

        return parsed.GetEnumUnderlyingType()?.ElementType switch
        {
            ElementType.I1 => (sbyte.MinValue, sbyte.MaxValue, past + "a signed byte."),
            ElementType.U1 => (byte.MinValue, byte.MaxValue, past + "an unsigned byte."),
            ElementType.I2 => (short.MinValue, short.MaxValue, past + "an Int16."),
            ElementType.U2 => (ushort.MinValue, ushort.MaxValue, past + "a UInt16."),
            ElementType.U4 => (uint.MinValue, uint.MaxValue, past + "a UInt32."),
            ElementType.I8 => (long.MinValue, long.MaxValue, past + "an Int64."),
            ElementType.U8 => (0, long.MaxValue, past + "a UInt64."),
            _ => (int.MinValue, int.MaxValue, past + "an Int32.")
        };
    }

    private static CilInstruction Narrowing(TypeDefinition parsed)
    {
        return new CilInstruction(parsed.GetEnumUnderlyingType()?.ElementType switch
        {
            ElementType.I1 => CilOpCodes.Conv_I1,
            ElementType.U1 => CilOpCodes.Conv_U1,
            ElementType.I2 => CilOpCodes.Conv_I2,
            ElementType.U2 => CilOpCodes.Conv_U2,
            ElementType.U4 => CilOpCodes.Conv_U4,
            ElementType.I8 or ElementType.U8 => CilOpCodes.Nop,
            _ => CilOpCodes.Conv_I4
        });
    }

    // Enum.Parse<TEnum>(string[, bool]) or Enum.TryParse<TEnum>(string, [bool, ]out TEnum) over an enum of the module.
    private static TypeDefinition? ParsedEnum(CilInstruction instruction)
    {
        if (instruction is not
            {
                OpCode.Code: CilCode.Call,
                Operand: MethodSpecification
                {
                    Method: { Name.Value: nameof(Enum.Parse) or nameof(Enum.TryParse) } method,
                    Signature.TypeArguments: [var argument]
                }
            }
            || method.DeclaringType?.IsTypeOf("System", "Enum") != true
            || method.Signature?.ParameterTypes is not [{ ElementType: ElementType.String }, ..] parameters
            || OwnDefinitions.FindType(argument) is not { IsEnum: true } parsed)
            return null;

        var trying = method.Name == nameof(Enum.TryParse);
        var withCase = parameters.Count == (trying ? 3 : 2);
        if (withCase && parameters[1].ElementType != ElementType.Boolean) return null;

        return parameters.Count == (trying ? 2 : 1) || withCase ? parsed : null;
    }

    // Folded contains the names in invariant upper case.
    private sealed record Table(FieldDefinition Names, FieldDefinition Folded, FieldDefinition Values);
}
