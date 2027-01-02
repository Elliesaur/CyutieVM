using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Drive;

/// <summary>The host side of a suspension for a probe's program to resume.</summary>
internal static class HostSuspension
{
    /// <summary>The name a probe gives the host call that reports a suspension.</summary>
    public const string HostCall = "theHostCarriesTheActivationOn";

    /// <summary>The name a probe gives the host call that a resumed program passes its result to.</summary>
    public const string Reports = "theResumedProgramReports";

    /// <summary>The field with the result that was reported last.</summary>
    public const string ResultField = "Result";

    /// <summary>The field with the number of reports.</summary>
    public const string CountField = "Count";

    public const string HolderName = "Builder";

    private const string Resuming = "System.Runtime.CompilerServices";

    private const string StateMachine = "IAsyncStateMachine";

    private const MethodAttributes Implements = MethodAttributes.Public | MethodAttributes.Virtual
        | MethodAttributes.NewSlot | MethodAttributes.Final | MethodAttributes.HideBySig;

    /// <summary>Declares the members the two host calls reach.</summary>
    public static IReadOnlyDictionary<string, IMethodDescriptor> DeclaredIn(ModuleDefinition module, string named)
    {
        var scope = module.CorLibTypeFactory.CorLibScope
                    ?? throw new InvalidOperationException(
                        "This module has no core library reference and no state machine is declared against one.");

        var forced = new TypeReference(module, scope, Resuming, StateMachine);
        var machine = new TypeDefinition(
            named,
            "Machine",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.ToTypeDefOrRef());

        machine.Interfaces.Add(new InterfaceImplementation(forced));
        module.TopLevelTypes.Add(machine);
        Empty(machine, "MoveNext", module.CorLibTypeFactory.Void, []);
        Empty(machine, "SetStateMachine", module.CorLibTypeFactory.Void, [forced.ToTypeSignature(false)]);

        var holder = new TypeDefinition(
            named,
            HolderName,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.ToTypeDefOrRef());

        module.TopLevelTypes.Add(holder);

        // Private like most program methods to force the host to reach a target the engine cannot call directly.
        var told = new MethodDefinition(
            "AwaitUnsafeOnCompleted",
            MethodAttributes.Private | MethodAttributes.Static,
            MethodSignature.CreateStatic(
                module.CorLibTypeFactory.Void,
                1,
                [
                    new GenericParameterSignature(module, GenericParameterType.Method, 0)
                        .MakeByReferenceType()
                ]));

        told.GenericParameters.Add(new GenericParameter("TStateMachine"));
        holder.Methods.Add(told);
        told.CilMethodBody = new CilMethodBody();
        told.CilMethodBody.Instructions.Add(CilOpCodes.Ret);

        return new Dictionary<string, IMethodDescriptor>(StringComparer.Ordinal)
        {
            [HostCall] = new MethodSpecification(
                told, new GenericInstanceMethodSignature([machine.ToTypeSignature()])),
            [Reports] = Reporting(holder, module.CorLibTypeFactory)
        };
    }

    private static MethodDefinition Reporting(TypeDefinition holder, CorLibTypeFactory corlib)
    {
        var result = new FieldDefinition(
            ResultField, FieldAttributes.Public | FieldAttributes.Static, corlib.UInt64);
        var count = new FieldDefinition(
            CountField, FieldAttributes.Public | FieldAttributes.Static, corlib.Int32);
        holder.Fields.Add(result);
        holder.Fields.Add(count);

        var reports = new MethodDefinition(
            "Report",
            MethodAttributes.Private | MethodAttributes.Static,
            MethodSignature.CreateStatic(corlib.Void, [corlib.UInt64]));
        holder.Methods.Add(reports);
        reports.CilMethodBody = new CilMethodBody();
        var code = reports.CilMethodBody.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Stsfld, result);
        code.Add(CilOpCodes.Ldsfld, count);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stsfld, count);
        code.Add(CilOpCodes.Ret);

        return reports;
    }

    private static void Empty(
        TypeDefinition holder, string called, TypeSignature resultType, TypeSignature[] takes)
    {
        var member = new MethodDefinition(
            called, Implements, MethodSignature.CreateInstance(resultType, takes));

        holder.Methods.Add(member);
        member.CilMethodBody = new CilMethodBody();
        member.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
    }
}
