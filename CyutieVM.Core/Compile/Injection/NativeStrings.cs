using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Replaces the string literals of types kept native with code that builds them at run time.</summary>
internal static class NativeStrings
{
    public static void Encrypt(ModuleDefinition module, IReadOnlyList<TypeDefinition> landed, ulong naming)
    {
        var importer = new ReferenceImporter(module);
        var characters = module.CorLibTypeFactory.Char.ToTypeDefOrRef();
        var spell = importer.ImportMethod(
            typeof(string).GetConstructor([typeof(char[])])
            ?? throw new EmissionException("The host has no string constructor that takes a character array."));

        var random = new SeededRandom(naming);
        foreach (var type in landed.SelfAndNested())
        {
            // Literal fields are removed because their uses are already inlined.
            foreach (var field in type.Fields.Where(IsText).ToArray()) type.Fields.Remove(field);

            foreach (var method in type.Methods)
                EncryptMethod(method, characters, spell, random);
        }
    }

    private static bool IsText(FieldDefinition field)
    {
        return field.IsLiteral && field.Constant is { Type: ElementType.String };
    }

    private static void EncryptMethod(
        MethodDefinition method, ITypeDefOrRef characters, IMethodDescriptor spell, SeededRandom random)
    {
        if (method.CilMethodBody is not { } body) return;

        // Each literal is decoded before the next starts and one pair of locals serves the whole body.
        var corlib = method.DeclaringType!.DeclaringModule!.CorLibTypeFactory;
        var held = new CilLocalVariable(corlib.Char.MakeSzArrayType());
        var place = new CilLocalVariable(corlib.Int32);
        if (!Encrypt(body.Instructions, characters, spell, held, place, random)) return;

        body.LocalVariables.Add(held);
        body.LocalVariables.Add(place);
        body.InitializeLocals = true;

        body.Instructions.ExpandMacros();
        body.Instructions.OptimizeMacros();
    }

    private static bool Encrypt(
        CilInstructionCollection code,
        ITypeDefOrRef characters,
        IMethodDescriptor spell,
        CilLocalVariable held,
        CilLocalVariable place,
        SeededRandom random)
    {
        var changed = false;
        for (var at = 0; at < code.Count; at++)
        {
            if (code[at].OpCode.Code != CilCode.Ldstr || code[at].Operand is not string { Length: > 0 } literal)
                continue;

            changed = true;
            var word = random.NextUInt64();
            var opens = new CilInstructionLabel();
            var tests = new CilInstructionLabel();

            // Each character is xored with the key byte chosen by its index.
            code[at].ReplaceWith(CilOpCodes.Ldc_I4, literal.Length);
            var next = at + 1;
            code.Insert(next++, CilOpCodes.Newarr, characters);
            code.Insert(next++, CilOpCodes.Stloc, held);
            for (var one = 0; one < literal.Length; one++)
            {
                code.Insert(next++, CilOpCodes.Ldloc, held);
                code.Insert(next++, CilOpCodes.Ldc_I4, one);
                code.Insert(next++, CilOpCodes.Ldc_I4, literal[one] ^ ByteAt(word, one));
                code.Insert(next++, CilOpCodes.Stelem_I2);
            }

            code.Insert(next++, CilOpCodes.Ldc_I4_0);
            code.Insert(next++, CilOpCodes.Stloc, place);
            code.Insert(next++, CilOpCodes.Br, tests);

            // The labels must be indexed after all inserts because an insert shifts earlier indexes.
            var opensAt = next;
            code.Insert(next++, CilOpCodes.Ldloc, held);
            code.Insert(next++, CilOpCodes.Ldloc, place);
            code.Insert(next++, CilOpCodes.Ldloc, held);
            code.Insert(next++, CilOpCodes.Ldloc, place);
            code.Insert(next++, CilOpCodes.Ldelem_U2);
            code.Insert(next++, CilOpCodes.Ldc_I8, unchecked((long)word));
            code.Insert(next++, CilOpCodes.Ldloc, place);
            code.Insert(next++, CilOpCodes.Ldc_I4_7);
            code.Insert(next++, CilOpCodes.And);
            code.Insert(next++, CilOpCodes.Ldc_I4_8);
            code.Insert(next++, CilOpCodes.Mul);
            code.Insert(next++, CilOpCodes.Shr_Un);
            code.Insert(next++, CilOpCodes.Conv_I4);
            code.Insert(next++, CilOpCodes.Ldc_I4, 0xFF);
            code.Insert(next++, CilOpCodes.And);
            code.Insert(next++, CilOpCodes.Xor);
            code.Insert(next++, CilOpCodes.Conv_U2);
            code.Insert(next++, CilOpCodes.Stelem_I2);
            code.Insert(next++, CilOpCodes.Ldloc, place);
            code.Insert(next++, CilOpCodes.Ldc_I4_1);
            code.Insert(next++, CilOpCodes.Add);
            code.Insert(next++, CilOpCodes.Stloc, place);

            var testsAt = next;
            code.Insert(next++, CilOpCodes.Ldloc, place);
            code.Insert(next++, CilOpCodes.Ldc_I4, literal.Length);
            code.Insert(next++, CilOpCodes.Blt, opens);

            code.Insert(next++, CilOpCodes.Ldloc, held);
            code.Insert(next, CilOpCodes.Newobj, spell);
            opens.Instruction = code[opensAt];
            tests.Instruction = code[testsAt];
            at = next;
        }

        return changed;
    }

    private static int ByteAt(ulong word, int place)
    {
        return (int)((word >> (8 * (place & 7))) & 0xFF);
    }
}
