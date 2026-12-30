using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces each delegate over a struct method with one over a class that contains a copy of the struct.
/// </summary>
internal sealed class StructMethodDelegateRewrite : SiteRewrite<IList<CilInstruction>>
{
    private static readonly SequencePattern<CilInstruction> StructDelegate =
        new CilInstructionPattern(operand => operand is TypeDefinition, CilCode.Box)
        + new CilInstructionPattern(operand => operand is MethodDefinition, CilCode.Ldftn)
        + new CilInstructionPattern(
            operand => DelegateShape.IsDelegateConstructor(operand as IMethodDescriptor), CilCode.Newobj);

    private readonly Dictionary<TypeDefinition, Receiver> _receivers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MethodDefinition, MethodDefinition> _forwards = new(ReferenceEqualityComparer.Instance);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code == CilCode.Ldftn);
    }

    protected override IEnumerable<IList<CilInstruction>> Sites(RewriteContext context, LiftedBody body)
    {
        return InstructionWindows.Matching(body.Body.Instructions, StructDelegate)
            .Where(site => Wanted(
                context.Module, (TypeDefinition)site[0].Operand!, (MethodDefinition)site[1].Operand!));
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, IList<CilInstruction> site)
    {
        var (box, pointer) = (site[0], site[1]);
        var receiver = ReceiverOf(context.Module, (TypeDefinition)box.Operand!);
        var target = (MethodDefinition)pointer.Operand!;
        box.ReplaceWith(CilOpCodes.Call, receiver.Factory);
        pointer.Operand = ForwardOf(receiver, target);
    }

    private static bool Wanted(ModuleDefinition module, TypeDefinition shape, MethodDefinition target)
    {
        return shape is { IsValueType: true, IsEnum: false }
               && ReferenceEquals(shape.DeclaringModule, module)
               && shape.GenericParameters.Count == 0
               && ReferenceEquals(target.DeclaringType, shape)
               && !target.IsStatic
               && !target.IsVirtual
               && target.GenericParameters.Count == 0
               && target.Signature is not null;
    }

    private Receiver ReceiverOf(ModuleDefinition module, TypeDefinition shape)
    {
        if (_receivers.TryGetValue(shape, out var known)) return known;

        var holder = new TypeDefinition(
            null,
            $"StructReceiver{_receivers.Count}",
            TypeAttributes.Sealed | TypeAttributes.NotPublic,
            module.DefaultImporter.ImportType(typeof(object)));
        var value = new FieldDefinition("Value", FieldAttributes.Public, new FieldSignature(shape.ToTypeSignature()));
        holder.Fields.Add(value);

        var empty = new MethodDefinition(
            ".ctor",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
        empty.CilMethodBody = new CilMethodBody();
        var build = empty.CilMethodBody.Instructions;
        build.Add(CilOpCodes.Ldarg_0);
        build.Add(new CilInstruction(
            CilOpCodes.Call, module.DefaultImporter.ImportMethod(typeof(object).GetConstructor(Type.EmptyTypes)!)));
        build.Add(CilOpCodes.Ret);
        holder.Methods.Add(empty);

        var factory = new MethodDefinition(
            "Make",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(holder.ToTypeSignature(), new TypeSignature[] { shape.ToTypeSignature() }));
        factory.CilMethodBody = new CilMethodBody();
        var make = factory.CilMethodBody.Instructions;
        var made = new CilLocalVariable(holder.ToTypeSignature());
        factory.CilMethodBody.LocalVariables.Add(made);
        make.Add(new CilInstruction(CilOpCodes.Newobj, empty));
        make.Add(new CilInstruction(CilOpCodes.Stloc, made));
        make.Add(new CilInstruction(CilOpCodes.Ldloc, made));
        make.Add(CilOpCodes.Ldarg_0);
        make.Add(new CilInstruction(CilOpCodes.Stfld, value));
        make.Add(new CilInstruction(CilOpCodes.Ldloc, made));
        make.Add(CilOpCodes.Ret);
        holder.Methods.Add(factory);

        module.TopLevelTypes.Add(holder);
        if (holder.MetadataToken.Rid == 0) module.TokenAllocator.AssignNextAvailableToken(holder);

        return _receivers[shape] = new Receiver(holder, value, factory);
    }

    private MethodDefinition ForwardOf(Receiver receiver, MethodDefinition target)
    {
        if (_forwards.TryGetValue(target, out var known)) return known;

        var signature = target.Signature!;
        var forward = new MethodDefinition(
            $"{target.Name}On{_forwards.Count}",
            MethodAttributes.Public | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes.ToArray()));
        forward.CilMethodBody = new CilMethodBody();
        var il = forward.CilMethodBody.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(new CilInstruction(CilOpCodes.Ldflda, receiver.Value));
        foreach (var parameter in forward.Parameters)
            il.Add(CilOpCodes.Ldarg, parameter);

        il.Add(new CilInstruction(CilOpCodes.Call, target));
        il.Add(CilOpCodes.Ret);
        receiver.Type.Methods.Add(forward);

        return _forwards[target] = forward;
    }

    private sealed class Receiver
    {
        public Receiver(TypeDefinition type, FieldDefinition value, MethodDefinition factory)
        {
            Type = type;
            Value = value;
            Factory = factory;
        }

        public TypeDefinition Type { get; }

        public FieldDefinition Value { get; }

        public MethodDefinition Factory { get; }
    }
}
