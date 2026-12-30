using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Copies the methods a reading calls to give each reading its own. A method that every reading called would be one
///     place to answer them all from.
/// </summary>
internal sealed class MethodCopies
{
    private readonly IlTarget _target;

    public MethodCopies(IlTarget target)
    {
        _target = target;
    }

    /// <summary>
    ///     Copies a method and every method of its type it relies on into a type of their own. The copy of the method
    ///     comes first.
    /// </summary>
    public IReadOnlyList<MethodDefinition> Copy(MethodDefinition method, HashForm form)
    {
        var module = _target.Holder.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");
        var owner = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Abstract,
            module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        _target.Holder.NestedTypes.Add(owner);

        var relied = Relied(method);
        var cloner = new MemberCloner(module);
        foreach (var one in relied)
        {
            // The cloner finds the target of a branch by its offset.
            one.CilMethodBody!.Instructions.CalculateOffsets();
            cloner.Include(one);
        }

        var cloned = cloner.Clone();
        foreach (var one in relied)
        {
            var copy = cloned.GetClonedMember(one);
            copy.Name = _target.NextName();
            copy.Attributes = EngineAccess.Member;
            owner.Methods.Add(copy);
            if (Mixes(copy)) copy.CilMethodBody = Mix(module, form);

            foreach (var instruction in copy.CilMethodBody!.Instructions)
                if (instruction.Operand == method.DeclaringType)
                    instruction.Operand = owner;
        }

        return [.. relied.Select(cloned.GetClonedMember)];
    }

    private static List<MethodDefinition> Relied(MethodDefinition method)
    {
        List<MethodDefinition> relied = [method];
        for (var at = 0; at < relied.Count; at++)
            foreach (var instruction in relied[at].CilMethodBody!.Instructions)
                if (instruction.Operand is MethodDefinition callee && callee.DeclaringType == method.DeclaringType
                    && !relied.Contains(callee))
                    relied.Add(callee);

        return relied;
    }

    // The one method that takes a hash and a word and returns a hash is where the forms of the copies differ.
    private static bool Mixes(MethodDefinition method)
    {
        return method.Signature is { ReturnType.ElementType: ElementType.U8, ParameterTypes: [var hash, var value] }
               && hash.ElementType is ElementType.U8 && value.ElementType is ElementType.U8;
    }

    private static CilMethodBody Mix(ModuleDefinition module, HashForm form)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        var hash = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        body.LocalVariables.Add(hash);
        List<CilInstruction> il =
        [
            new CilInstruction(CilOpCodes.Ldarg_0),
            new CilInstruction(CilOpCodes.Stloc, hash),
            new CilInstruction(CilOpCodes.Ldarg_1)
        ];
        form.Write(il, hash, module.DefaultImporter);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ret));
        body.Instructions.AddRange(il);

        return body;
    }
}
