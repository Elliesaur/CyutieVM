using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>Writes values as text so values from two compiles can be compared.</summary>
internal static class Canonical
{
    private const int Deepest = 16;

    private static readonly ConditionalWeakTable<object, string> Texts = new();

    public static string Of(object? value)
    {
        var text = new StringBuilder();
        Write(text, value, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);

        return text.ToString();
    }

    /// <summary>Writes one value as text and caches the text of an object that does not change.</summary>
    public static string OfCached(object? value)
    {
        if (value is null) return "null";

        return Texts.GetValue(value, static settled => Of(settled));
    }

    public static string BodyOf(MethodDefinition? method)
    {
        if (method?.CilMethodBody is not { } body) return "no body";

        var text = new StringBuilder();
        var code = body.Instructions;
        var at = new Dictionary<CilInstruction, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < code.Count; index++) at[code[index]] = index;

        text.Append(method.FullName).Append('|');
        foreach (var local in body.LocalVariables) text.Append(local.VariableType.FullName).Append(';');
        text.Append('|');
        foreach (var handler in body.ExceptionHandlers)
            text.Append(handler.HandlerType).Append(':')
                .Append(Label(handler.TryStart, at)).Append('-').Append(Label(handler.TryEnd, at)).Append(':')
                .Append(Label(handler.HandlerStart, at)).Append('-').Append(Label(handler.HandlerEnd, at)).Append(':')
                .Append(Label(handler.FilterStart, at)).Append(':')
                .Append(handler.ExceptionType?.FullName).Append(';');
        text.Append('|');
        foreach (var instruction in code)
        {
            text.Append(instruction.OpCode.Code).Append(' ');
            text.Append(Operand(instruction.Operand, at)).Append(';');
        }

        return text.ToString();
    }

    private static string Label(ICilLabel? label, IReadOnlyDictionary<CilInstruction, int> at)
    {
        return label switch
        {
            null => "-",
            CilInstructionLabel { Instruction: { } target } => at.TryGetValue(target, out var index)
                ? index.ToString(CultureInfo.InvariantCulture)
                : "?",
            _ => label.Offset.ToString(CultureInfo.InvariantCulture)
        };
    }

    private static string Operand(object? operand, IReadOnlyDictionary<CilInstruction, int> at)
    {
        return operand switch
        {
            null => "",
            ICilLabel label => Label(label, at),
            IList<ICilLabel> labels => string.Join(",", labels.Select(one => Label(one, at))),
            CilLocalVariable local => "local " + local.Index.ToString(CultureInfo.InvariantCulture),
            Parameter parameter => "argument " + parameter.MethodSignatureIndex.ToString(CultureInfo.InvariantCulture),
            IFullNameProvider named => named.FullName,
            string literal => "\"" + literal + "\"",
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => operand.ToString() ?? ""
        };
    }

    private static void Write(StringBuilder text, object? value, HashSet<object> open, int depth)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                return;
            case string literal:
                text.Append('"').Append(literal).Append('"');
                return;
            case Enum named:
                text.Append(named);
                return;
            case IFormattable number when value.GetType().IsPrimitive || value is decimal:
                text.Append(number.ToString(null, CultureInfo.InvariantCulture));
                return;
            case bool flag:
                text.Append(flag ? "true" : "false");
                return;
            case char character:
                text.Append(character);
                return;
            case IFullNameProvider member:
                text.Append(member.FullName);
                return;
            case CilInstruction instruction:
                text.Append(instruction.OpCode.Code).Append(' ').Append(instruction.Operand);
                return;
        }

        if (depth > Deepest)
        {
            text.Append("deep");
            return;
        }

        var type = value.GetType();
        if (!type.IsValueType && !open.Add(value))
        {
            text.Append("again");
            return;
        }

        try
        {
            if (value is IDictionary dictionary)
            {
                List<(string Key, object? Value)> entries = [];
                foreach (DictionaryEntry entry in dictionary) entries.Add((Of(entry.Key), entry.Value));
                text.Append('{');
                foreach (var (key, entryValue) in entries.OrderBy(one => one.Key, StringComparer.Ordinal))
                {
                    text.Append(key).Append(':');
                    Write(text, entryValue, open, depth + 1);
                    text.Append(',');
                }

                text.Append('}');
                return;
            }

            if (value is IEnumerable sequence)
            {
                text.Append('[');
                foreach (var item in sequence)
                {
                    Write(text, item, open, depth + 1);
                    text.Append(',');
                }

                text.Append(']');
                return;
            }

            text.Append(type.Name).Append('(');
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                text.Append(field.Name).Append('=');
                Write(text, field.GetValue(value), open, depth + 1);
                text.Append(';');
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0) continue;

                text.Append(property.Name).Append('=');
                object? read;
                try
                {
                    read = property.GetValue(value);
                }
                catch (TargetInvocationException)
                {
                    read = "unread";
                }

                Write(text, read, open, depth + 1);
                text.Append(';');
            }

            text.Append(')');
        }
        finally
        {
            if (!type.IsValueType) open.Remove(value);
        }
    }
}
