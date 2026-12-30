using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Cil;

internal sealed class TypeNameLookups
{
    private readonly ModuleDefinition _module;
    private readonly IMethodDescriptor _fromHandle;
    private readonly IMethodDescriptor _executing;
    private readonly IMethodDescriptor _sameAssembly;

    private TypeNameLookups(ModuleDefinition module)
    {
        _module = module;
        var importer = module.DefaultImporter;
        _fromHandle = importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
        _executing = importer.ImportMethod(typeof(Assembly).GetMethod(nameof(Assembly.GetExecutingAssembly))!);
        _sameAssembly = importer.ImportMethod(typeof(Assembly).GetMethod("op_Equality")!);
    }

    /// <summary>Rewrites the lookups of one module.</summary>
    /// <exception cref="NotSupportedException">Occurs when a lookup's name is not a constant.</exception>
    public static void Run(ModuleDefinition module)
    {
        var rewrite = new TypeNameLookups(module);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && body.Instructions.Any(IsLookup))
                rewrite.Rewrite(method, body);
    }

    private void Rewrite(MethodDefinition method, CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        foreach (var call in instructions.Where(IsLookup).ToList())
        {
            // Read inside the loop because each rewritten lookup changes the body.
            var view = LiftedBody.Of(body);
            var stack = view.Stack;
            var callee = (IMethodDescriptor)call.Operand!;
            var arity = callee.Signature!.ParameterTypes.Count;
            var producers = Enumerable.Range(0, arity).Select(at => stack.Find(call, arity - 1 - at)).ToList();
            if (producers[0] is not { OpCode.Code: CilCode.Ldstr, Operand: string name }
                || producers.Skip(1).Any(flag => flag?.IsLdcI4() != true))
                throw new NotSupportedException(
                    $"'{method.FullName}' looks a type up by a name it computes but the program's own types ship under "
                    + "drawn names.");

            var flags = producers.Skip(1).Select(flag => flag!.GetLdcI4Constant()).ToList();
            var found = Declared(name, flags is [_, not 0], callee.Signature.HasThis);
            var receiver = callee.Signature.HasThis ? ThisAssembly(stack.Find(call, arity), view) : null;

            // A name that belongs to no program type finds nothing in this assembly.
            if (found is null && (receiver is null || flags is [not 0, ..])) continue;

            foreach (var made in producers.Concat(receiver ?? [])) made!.ReplaceWithNop();

            if (found is null)
                call.ReplaceWith(CilOpCodes.Ldnull);
            else if (!callee.Signature.HasThis || receiver is not null)
                Found(instructions, call, found);
            else
                Tested(instructions, call, found);
        }

        instructions.OptimizeMacros();
    }

    private void Found(CilInstructionCollection instructions, CilInstruction call, TypeDefinition found)
    {
        instructions.Insert(instructions.IndexOf(call), new CilInstruction(CilOpCodes.Ldtoken, found));
        call.ReplaceWith(CilOpCodes.Call, _fromHandle);
    }

    // Another assembly may be read at run time and is assumed to declare no program types.
    private void Tested(CilInstructionCollection instructions, CilInstruction call, TypeDefinition found)
    {
        var other = new CilInstruction(CilOpCodes.Ldnull);
        instructions.InsertRange(instructions.IndexOf(call),
        [
            new CilInstruction(CilOpCodes.Call, _executing),
            new CilInstruction(CilOpCodes.Call, _sameAssembly),
            new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(other)),
            new CilInstruction(CilOpCodes.Ldtoken, found),
            new CilInstruction(CilOpCodes.Call, _fromHandle),
            new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(call)),
            other
        ]);
        call.ReplaceWith(CilOpCodes.Nop);
    }

    // Only Type.GetType reads an assembly qualified name. A name qualified with another assembly finds no type here.
    private TypeDefinition? Declared(string name, bool ignoresCase, bool fromAssembly)
    {
        var comma = name.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0 && (fromAssembly || !string.Equals(name[(comma + 1)..].Split(',')[0].Trim(),
                _module.Assembly?.Name, StringComparison.OrdinalIgnoreCase)))
            return null;

        var typeName = (comma >= 0 ? name[..comma] : name).Trim();
        var comparison = ignoresCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        return _module.GetAllTypes().FirstOrDefault(type => string.Equals(type.FullName, typeName, comparison));
    }

    // The host cannot give an assembly for a program type's typeof and the whole chain is removed.
    private static List<CilInstruction>? ThisAssembly(CilInstruction? receiver, LiftedBody view)
    {
        if (receiver?.Operand is not IMethodDescriptor { DeclaringType: { } owner } made) return null;

        if (made.Name == nameof(Assembly.GetExecutingAssembly) && owner.IsTypeOf("System.Reflection", "Assembly"))
            return [receiver];

        return made.Name == "get_Assembly"
               && owner.IsTypeOf("System", "Type")
               && ReflectionSiteLowering.OwnTypeof(view, receiver, 0) is var (_, making)
            ? [receiver, .. making]
            : null;
    }

    private static bool IsLookup(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && callee.Name == nameof(Type.GetType)
               && callee.Signature is { ParameterTypes: [{ } named, ..] parameters } signature
               && named.IsTypeOf("System", "String")
               && parameters.Skip(1).All(flag => flag.IsTypeOf("System", "Boolean"))
               && (signature.HasThis
                   ? callee.DeclaringType?.IsTypeOf("System.Reflection", "Assembly") == true
                   : callee.DeclaringType?.IsTypeOf("System", "Type") == true);
    }
}
