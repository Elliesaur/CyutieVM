using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Generate.Requirements;

/// <summary>The facts about an assembly that its engine's requirements are derived from.</summary>
internal sealed class ModuleFacts
{
    private ModuleFacts()
    {
    }

    public bool AnyDistinction { get; private init; }

    public bool AnyFault { get; private init; }

    public bool AnySuspension { get; private init; }

    /// <summary>Gets the proven number of suspensions open at once. Zero means none is proven.</summary>
    public int SuspensionBound { get; private init; }

    public bool AnyConcurrentEntry { get; private init; }

    public bool Library { get; private init; }

    /// <summary>Gets how many types an engine for this assembly may have to tell apart.</summary>
    public int TypesNamed { get; private init; }

    public static ModuleFacts Scan(ModuleDefinition module)
    {
        var anyDistinction = module.ManagedEntryPointMethod is { } entry && PassesReference(entry);
        var anyFault = false;
        var anySuspension = false;
        var anyTypeInitializer = false;
        var typesNamed = 0;

        foreach (var type in module.GetAllTypes())
        {
            typesNamed += 2;
            if (ToolchainTypes.IsToolchainOwn(type)) continue;

            foreach (var method in type.Methods)
            {
                anyTypeInitializer |= method.IsConstructor && method.IsStatic;

                if (method.CilMethodBody is not { } body) continue;

                anyFault |= body.ExceptionHandlers.Count > 0;

                var holdsAReference = HasReference(method, body);
                foreach (var instruction in body.Instructions)
                {
                    anyFault |= Faults(instruction.OpCode);
                    anyDistinction |= IsTypeQuery(instruction.OpCode.Code)
                        || (holdsAReference && Compares(instruction.OpCode.Code))
                        || Leaves(instruction);
                    anySuspension |= instruction.Operand is IMethodDescriptor called
                        && AsyncBuilderMarshal.IsBuilder(called.DeclaringType);
                }
            }
        }

        return new ModuleFacts
        {
            AnyDistinction = anyDistinction,
            AnyFault = anyFault || anyTypeInitializer,
            AnySuspension = anySuspension,
            SuspensionBound = anySuspension ? OpenSuspensions.Bound(module) : 0,
            Library = module.ManagedEntryPointMethod is null,
            TypesNamed = typesNamed + BoxIdentities.Instantiations(module)
        };
    }

    public ModuleFacts Entered(bool concurrently)
    {
        return new ModuleFacts
        {
            AnyDistinction = AnyDistinction,
            AnyFault = AnyFault,
            AnySuspension = AnySuspension,
            SuspensionBound = SuspensionBound,
            TypesNamed = TypesNamed,
            Library = Library,
            AnyConcurrentEntry = concurrently
        };
    }

    private static bool HasReference(MethodDefinition method, CilMethodBody body)
    {
        if (PassesReference(method)) return true;

        foreach (var local in body.LocalVariables)
            if (!local.VariableType.IsValueType)
                return true;

        foreach (var instruction in body.Instructions)
            switch (instruction.OpCode.Code)
            {
                case CilCode.Ldnull:
                case CilCode.Ldstr:
                case CilCode.Newobj:
                case CilCode.Newarr:
                case CilCode.Box:
                case CilCode.Ldelem_Ref:
                    return true;

                case CilCode.Ldfld:
                case CilCode.Ldsfld:
                    if (instruction.Operand is IFieldDescriptor read
                        && read.Signature is { } field
                        && !field.FieldType.IsValueType)
                        return true;

                    break;
            }

        return false;
    }

    private static bool PassesReference(MethodDefinition method)
    {
        if (!method.IsStatic && method.DeclaringType?.IsValueType == false) return true;

        return method.Signature is { } signature && SignatureHasReference(signature);
    }

    private static bool Leaves(CilInstruction instruction)
    {
        if (instruction.Operand is MethodDefinition) return false;

        return instruction.Operand is IMethodDescriptor { Signature: { } signature }
            && SignatureHasReference(signature);
    }

    private static bool SignatureHasReference(MethodSignatureBase signature)
    {
        if (!signature.ReturnType.IsValueType) return true;

        foreach (var parameter in signature.ParameterTypes)
            if (!parameter.IsValueType)
                return true;

        return false;
    }

    private static bool IsTypeQuery(CilCode code)
    {
        return code is CilCode.Isinst
            or CilCode.Castclass
            or CilCode.Unbox
            or CilCode.Unbox_Any
            or CilCode.Ldtoken
            or CilCode.Ldvirtftn;
    }

    private static bool Compares(CilCode code)
    {
        return code is CilCode.Ceq
            or CilCode.Cgt_Un
            or CilCode.Beq
            or CilCode.Beq_S
            or CilCode.Bne_Un
            or CilCode.Bne_Un_S
            or CilCode.Brtrue
            or CilCode.Brtrue_S
            or CilCode.Brfalse
            or CilCode.Brfalse_S;
    }

    private static bool Faults(CilOpCode code)
    {
        if (code.Code is CilCode.Throw or CilCode.Rethrow) return true;

        if (code.Code is CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un) return true;

        if (code.Code is CilCode.Castclass or CilCode.Unbox or CilCode.Unbox_Any or CilCode.Ckfinite)
            return true;

        if (code.Code is CilCode.Newarr or CilCode.Newobj or CilCode.Box or CilCode.Ldlen or CilCode.Callvirt)
            return true;

        if (code.Code is CilCode.Ldfld
            or CilCode.Ldflda
            or CilCode.Stfld
            or CilCode.Ldobj
            or CilCode.Stobj
            or CilCode.Cpobj
            or CilCode.Cpblk
            or CilCode.Initblk)
            return true;

        return code.Mnemonic.StartsWith("ldelem", StringComparison.Ordinal)
            || code.Mnemonic.StartsWith("stelem", StringComparison.Ordinal)
            || code.Mnemonic.StartsWith("ldind", StringComparison.Ordinal)
            || code.Mnemonic.StartsWith("stind", StringComparison.Ordinal)
            || code.Mnemonic.Contains(".ovf", StringComparison.Ordinal);
    }
}
