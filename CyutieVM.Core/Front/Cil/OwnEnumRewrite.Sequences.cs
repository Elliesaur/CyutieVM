using System.Text;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Cil;

// The host would write the built member names. The replacement routine gets each element's text inside the program.
internal sealed partial class OwnEnumRewrite
{
    private readonly Dictionary<(TypeDefinition Element, ElementType? Separator), MethodDefinition> _texts = [];

    private void RewriteSequenceTexts(ModuleDefinition module, CilMethodBody body)
    {
        foreach (var call in body.Instructions)
            if (SequenceText(call) is { } site)
                call.Operand = TextsOf(module, site.Element, site.Separator);
    }

    // `string.Join<T>(separator, values)` and `string.Concat<T>(values)` over an enum of the program's own.
    private static (TypeDefinition Element, ElementType? Separator)? SequenceText(CilInstruction call)
    {
        if (call is not
            {
                OpCode.Code: CilCode.Call,
                Operand: MethodSpecification
                {
                    Method: { Signature: { } signature } method,
                    Signature.TypeArguments: [TypeDefOrRefSignature { Type: TypeDefinition { IsEnum: true } element }]
                }
            }
            || method.DeclaringType?.IsTypeOf("System", "String") != true)
            return null;

        return (method.Name?.Value, signature.ParameterTypes) switch
        {
            ("Join", [CorLibTypeSignature { ElementType: ElementType.String or ElementType.Char } separator, _]) =>
                (element, separator.ElementType),
            ("Concat", [_]) => (element, null),
            _ => null
        };
    }

    private MethodDefinition TextsOf(ModuleDefinition module, TypeDefinition element, ElementType? separator)
    {
        if (_texts.TryGetValue((element, separator), out var made)) return made;

        var corlib = module.CorLibTypeFactory;
        var value = element.ToTypeSignature(true);
        var sequence = corlib.CorLibScope.CreateTypeReference("System.Collections.Generic", "IEnumerable`1")
            .MakeGenericInstanceType(false, [value]);
        TypeSignature[] parameters = separator switch
        {
            ElementType.String => [corlib.String, sequence],
            ElementType.Char => [corlib.Char, sequence],
            _ => [sequence]
        };

        var routine = new MethodDefinition($"TextsOf{element.Name}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.String, parameters));
        // A constrained call would not reach the program's text routine for a flags enum.
        var flagsText = IsFlags(element) ? TextOf(module, element) : null;
        routine.CilMethodBody = Writing(module, routine, element, sequence, separator, flagsText);
        Holder(module).Methods.Add(routine);
        _texts[(element, separator)] = routine;

        return routine;
    }

    private static CilMethodBody Writing(
        ModuleDefinition module,
        MethodDefinition routine,
        TypeDefinition element,
        GenericInstanceTypeSignature sequence,
        ElementType? separator,
        MethodDefinition? flagsText)
    {
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var value = element.ToTypeSignature(true);
        var walking = corlib.CorLibScope.CreateTypeReference("System.Collections.Generic", "IEnumerator`1")
            .MakeGenericInstanceType(false, [value]);
        var item = new GenericParameterSignature(GenericParameterType.Type, 0);
        var yielding = corlib.CorLibScope.CreateTypeReference("System.Collections.Generic", "IEnumerator`1")
            .MakeGenericInstanceType(false, [item]);
        var append = importer.ImportMethod(
            typeof(StringBuilder).GetMethod(nameof(StringBuilder.Append), [typeof(string)])!);
        var text = corlib.String;

        var body = new CilMethodBody { InitializeLocals = true };
        var built = new CilLocalVariable(importer.ImportTypeSignature(typeof(StringBuilder)));
        var walker = new CilLocalVariable(walking);
        var first = new CilLocalVariable(corlib.Boolean);
        var current = new CilLocalVariable(value);
        foreach (var local in new[] { built, walker, first, current }) body.LocalVariables.Add(local);

        var values = routine.Parameters[separator is null ? 0 : 1];
        var il = body.Instructions;
        var given = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg, values);
        il.Add(CilOpCodes.Brtrue, given);
        il.Add(CilOpCodes.Ldstr, "values");
        il.Add(CilOpCodes.Newobj,
            importer.ImportMethod(typeof(ArgumentNullException).GetConstructor([typeof(string)])!));
        il.Add(CilOpCodes.Throw);

        given.Instruction = il.Add(CilOpCodes.Newobj, importer.ImportMethod(typeof(StringBuilder).GetConstructor([])!));
        il.Add(CilOpCodes.Stloc, built);
        il.Add(CilOpCodes.Ldarg, values);
        il.Add(CilOpCodes.Callvirt,
            sequence.ToTypeDefOrRef().CreateMemberReference("GetEnumerator", MethodSignature.CreateInstance(yielding)));
        il.Add(CilOpCodes.Stloc, walker);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Stloc, first);

        var next = new CilInstructionLabel();
        var done = new CilInstructionLabel();
        next.Instruction = il.Add(CilOpCodes.Ldloc, walker);
        il.Add(CilOpCodes.Callvirt, corlib.CorLibScope.CreateTypeReference("System.Collections", "IEnumerator")
            .CreateMemberReference("MoveNext", MethodSignature.CreateInstance(corlib.Boolean)));
        il.Add(CilOpCodes.Brfalse, done);

        if (separator is { } kind)
        {
            var leading = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldloc, first);
            il.Add(CilOpCodes.Brtrue, leading);
            il.Add(CilOpCodes.Ldloc, built);
            if (kind == ElementType.Char)
            {
                il.Add(CilOpCodes.Ldarga, routine.Parameters[0]);
                il.Add(CilOpCodes.Call, corlib.Char.Type.CreateMemberReference("ToString",
                    MethodSignature.CreateInstance(text)));
            }
            else
            {
                il.Add(CilOpCodes.Ldarg, routine.Parameters[0]);
            }

            il.Add(CilOpCodes.Callvirt, append);
            il.Add(CilOpCodes.Pop);
            leading.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, first);
        il.Add(CilOpCodes.Ldloc, walker);
        il.Add(CilOpCodes.Callvirt,
            walking.ToTypeDefOrRef().CreateMemberReference("get_Current", MethodSignature.CreateInstance(item)));
        il.Add(CilOpCodes.Stloc, current);
        il.Add(CilOpCodes.Ldloc, built);
        if (flagsText is not null)
        {
            il.Add(CilOpCodes.Ldloc, current);
            il.Add(CilOpCodes.Call, flagsText);
        }
        else
        {
            il.Add(CilOpCodes.Ldloca, current);
            il.Add(CilOpCodes.Constrained, element);
            il.Add(CilOpCodes.Callvirt, corlib.Object.Type.CreateMemberReference("ToString",
                MethodSignature.CreateInstance(text)));
        }

        il.Add(CilOpCodes.Callvirt, append);
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Br, next);

        done.Instruction = il.Add(CilOpCodes.Ldloc, walker);
        il.Add(CilOpCodes.Callvirt, corlib.CorLibScope.CreateTypeReference("System", "IDisposable")
            .CreateMemberReference("Dispose", MethodSignature.CreateInstance(corlib.Void)));
        il.Add(CilOpCodes.Ldloc, built);
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(typeof(StringBuilder).GetMethod(nameof(ToString), [])!));
        il.Add(CilOpCodes.Ret);

        return body;
    }
}
