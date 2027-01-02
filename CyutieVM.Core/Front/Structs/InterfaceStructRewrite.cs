using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Structs;

/// <summary>
///     Boxes each struct that is used through an interface into an object that implements the interface too. A box of
///     the engine has no dispatch slots.
/// </summary>
internal sealed class InterfaceStructRewrite : IInputRewrite
{
    private readonly Dictionary<TypeDefinition, StructHolder> _holders = new(ReferenceEqualityComparer.Instance);

    // The rewrite runs again once the generic types have their clones.
    public void Apply(RewriteContext context)
    {
        var shapes = FindBoxed(context.Module);
        if (ComparesObjects(context.Module))
            foreach (var shape in shapes)
                ValueEqualityMembers.WriteInherited(context.Module, shape);

        foreach (var shape in shapes)
            _holders[shape] = StructHolder.Declare(context.Module, shape, $"StructBox{_holders.Count}");

        foreach (var shape in shapes) _holders[shape].Implement(shape);

        if (_holders.Count == 0) return;

        foreach (var body in BodiesOf(context.Module)) Rewrite(body);
    }

    private List<TypeDefinition> FindBoxed(ModuleDefinition module)
    {
        HashSet<string>? viewed = null;
        HashSet<TypeDefinition> seen = new(_holders.Keys, ReferenceEqualityComparer.Instance);
        List<TypeDefinition> boxed = [];
        foreach (var body in BodiesOf(module))
        foreach (var instruction in body.Instructions)
            if (instruction is { OpCode.Code: CilCode.Box, Operand: TypeDefinition shape }
                && shape is { IsValueType: true, IsEnum: false, GenericParameters.Count: 0 }
                && ReferenceEquals(shape.DeclaringModule, module)
                && seen.Add(shape)
                && shape.Interfaces.Any(one => IsUsed(one.Interface, viewed ??= FindViewed(module))))
                boxed.Add(shape);

        return boxed;
    }

    private static bool IsUsed(ITypeDefOrRef? contract, HashSet<string> viewed)
    {
        return OwnDefinitions.FindType(contract) is not null
               || (contract?.FullName is { } name && viewed.Contains(name));
    }

    // Collects the framework interfaces that the program calls or tests an object through.
    private static HashSet<string> FindViewed(ModuleDefinition module)
    {
        HashSet<string> viewed = new(StringComparer.Ordinal);
        foreach (var body in BodiesOf(module))
        {
            CilInstruction? previous = null;
            foreach (var instruction in body.Instructions)
            {
                var type = instruction.OpCode.Code switch
                {
                    CilCode.Isinst or CilCode.Castclass => instruction.Operand as ITypeDefOrRef,
                    CilCode.Callvirt when previous?.OpCode.Code != CilCode.Constrained =>
                        (instruction.Operand as IMethodDescriptor)?.DeclaringType as ITypeDefOrRef,
                    _ => null
                };
                if (type?.FullName is { } name) viewed.Add(name);

                previous = instruction;
            }
        }

        return viewed;
    }

    private static bool ComparesObjects(ModuleDefinition module)
    {
        foreach (var body in BodiesOf(module))
        foreach (var instruction in body.Instructions)
            if (instruction.Operand is IMethodDescriptor callee && ComparesObjects(callee))
                return true;

        return false;
    }

    // A collection or a query over objects may compare them.
    private static bool ComparesObjects(IMethodDescriptor callee)
    {
        if (callee.DeclaringType?.IsTypeOf("System", "Object") == true)
            return callee.Name == "Equals" || callee.Name == "GetHashCode";

        IEnumerable<TypeSignature> arguments =
        [
            .. (callee.DeclaringType as TypeSpecification)?.Signature is GenericInstanceTypeSignature owner
                ? owner.TypeArguments
                : [],
            .. (callee as MethodSpecification)?.Signature?.TypeArguments ?? []
        ];

        return arguments.Any(argument => argument.ElementType == ElementType.Object
                                         || OwnDefinitions.FindType(argument) is { IsInterface: true });
    }

    private static List<CilMethodBody> BodiesOf(ModuleDefinition module)
    {
        return
        [
            .. module.GetAllTypes()
                .SelectMany(type => type.Methods)
                .Select(method => method.CilMethodBody)
                .OfType<CilMethodBody>()
        ];
    }

    private void Rewrite(CilMethodBody body)
    {
        List<(CilInstruction Instruction, StructHolder Holder)> sites = [];
        foreach (var instruction in body.Instructions)
            if (HolderOf(instruction) is { } holder)
                sites.Add((instruction, holder));

        if (sites.Count == 0) return;

        var stack = LiftedBody.Of(body).Stack;
        sites.RemoveAll(site => !IsHeld(stack, site.Instruction));
        foreach (var (instruction, holder) in sites) Rewrite(body, instruction, holder);

        body.Instructions.CalculateOffsets();
    }

    private StructHolder? HolderOf(CilInstruction instruction)
    {
        var shape = instruction.OpCode.Code switch
        {
            CilCode.Box or CilCode.Unbox or CilCode.Unbox_Any or CilCode.Isinst or CilCode.Castclass
                or CilCode.Ldtoken => instruction.Operand as TypeDefinition,
            CilCode.Ldftn or CilCode.Ldvirtftn when instruction.Operand is MethodDefinition { IsStatic: false } taken =>
                taken.DeclaringType,
            _ => null
        };

        return shape is not null && _holders.TryGetValue(shape, out var holder)
            ? holder
            : null;
    }

    // The text of a box that is only written is made from the value.
    private static bool IsHeld(StackProducers stack, CilInstruction instruction)
    {
        return instruction.OpCode.Code switch
        {
            CilCode.Box => !BoxedTextRewrite.IsTextOnlyBox(stack, instruction),
            CilCode.Ldtoken => IsCompared(stack, instruction),
            _ => true
        };
    }

    // The type of an object is the holder. A token the program reads for anything else stays the struct's.
    private static bool IsCompared(StackProducers stack, CilInstruction token)
    {
        return stack.Consumers(token) is [{ Instruction: var made }]
               && stack.Consumers(made) is [{ Instruction.Operand: IMethodDescriptor comparing }]
               && ReflectionSiteLowering.TryTypeEqualityKind(comparing, out _);
    }

    private static void Rewrite(CilMethodBody body, CilInstruction instruction, StructHolder holder)
    {
        switch (instruction.OpCode.Code)
        {
            case CilCode.Box:
                instruction.ReplaceWith(CilOpCodes.Call, holder.Factory);
                break;

            case CilCode.Unbox or CilCode.Unbox_Any:
                var reads = instruction.OpCode.Code == CilCode.Unbox ? CilOpCodes.Ldflda : CilOpCodes.Ldfld;
                instruction.ReplaceWith(CilOpCodes.Castclass, holder.Type);
                body.Instructions.Insert(
                    body.Instructions.IndexOf(instruction) + 1, new CilInstruction(reads, holder.Value));
                break;

            case CilCode.Ldftn or CilCode.Ldvirtftn:
                instruction.Operand = holder.Forward((MethodDefinition)instruction.Operand!);
                break;

            default:
                instruction.Operand = holder.Type;
                break;
        }
    }
}
