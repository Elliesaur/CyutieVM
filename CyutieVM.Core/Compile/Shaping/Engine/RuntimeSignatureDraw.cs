using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Gives the injected copy's own bodies a parameter list chosen for this build.</summary>
internal sealed class RuntimeSignatureDraw : IProtectionStage
{
    private const string Purpose = "runtime-signature/v1";

    private const int MostChosen = 3;

    public string Name => "signature draw";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Widen(injected, shaping.Keys, shaping.Roots);

        return injected;
    }

    public static int Widen(
        IReadOnlyList<TypeDefinition> injected, KeySchedule keys, IReadOnlyList<MethodDefinition> roots)
    {
        var bodies = injected.Methods().ToArray();
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, 4)));

        var sites = new Dictionary<MethodDefinition, List<(CilMethodBody Body, CilInstruction Call)>>();
        var refused = new HashSet<MethodDefinition>(roots);
        Survey(bodies, sites, refused);

        var grown = new HashSet<CilMethodBody>();
        var widened = 0;
        foreach (var method in bodies)
        {
            // The count is chosen for every body and the values only for a widened one. A different decision in an
            // earlier stage then changes only which values are chosen.
            var many = 1 + draw.Next(MostChosen);
            if (!Widenable(method, refused)) continue;
            if (method.DeclaringModule is not { } module) continue;

            // Each chosen value includes a share of the last argument where possible to stop it from being dropped. A
            // body with nothing to split masks its return value instead.
            var carried = ArgumentShare.StoredParameter(method);
            var masks = carried is null && ArgumentShare.Masks(method);
            var combined = carried?.ParameterType ?? (masks ? method.Signature!.ReturnType : null);

            // A body that can do neither keeps its parameter list. An unread value is free to strip and costs a push at
            // every call site.
            if (combined is null) continue;

            var chosen = new TypeSignature[many];
            for (var at = 0; at < many; at++)
                chosen[at] = combined is null ? ChooseType(module, draw) : Shared(module, combined, draw);

            Grow(method, chosen);

            List<Parameter> shares = [];
            for (var at = method.Parameters.Count - many; at < method.Parameters.Count; at++)
                shares.Add(method.Parameters[at]);

            if (carried is not null) ArgumentShare.Recombine(method, carried, shares);
            else if (masks) ArgumentShare.MaskReturn(method, shares);

            if (method.CilMethodBody is { } own) grown.Add(own);

            if (sites.TryGetValue(method, out var calls))
                foreach (var (body, call) in calls)
                {
                    Push(body, call, chosen, draw, carried is not null, masks ? combined : null);
                    grown.Add(body);
                }

            widened++;
        }

        // A push at a call site moves every target beyond it and can put it out of reach of a short branch. Branches
        // are sized after every push is in.
        foreach (var body in grown) body.SizeBranches();

        return widened;
    }

    private static void Survey(
        IReadOnlyList<MethodDefinition> bodies,
        Dictionary<MethodDefinition, List<(CilMethodBody Body, CilInstruction Call)>> sites,
        HashSet<MethodDefinition> refused)
    {
        HashSet<string> borrowed = [];

        foreach (var method in bodies)
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var at = 0; at < body.Instructions.Count; at++)
            {
                var instruction = body.Instructions[at];
                if (instruction.Operand is not IMethodDescriptor described) continue;

                if (described is not MethodDefinition called)
                {
                    // Referred to other than by the definition and so its call sites are unknown. Every body with that
                    // name keeps its shape.
                    if (described.Name?.ToString() is { } name) borrowed.Add(name);
                    continue;
                }

                if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt)
                {
                    // A prefix binds the instruction after it and the added values would go between the two. Such a
                    // site and the body it calls keep their shape.
                    if (at > 0 && IsPrefix(body.Instructions[at - 1]))
                    {
                        refused.Add(called);
                        continue;
                    }

                    if (!sites.TryGetValue(called, out var found)) sites[called] = found = [];
                    found.Add((body, instruction));
                    continue;
                }

                // A delegate built over the body or a token referring to it is not a site to push at.
                refused.Add(called);
            }
        }

        foreach (var method in bodies)
            if (method.Name?.ToString() is { } name && borrowed.Contains(name))
                refused.Add(method);
    }

    private static bool IsPrefix(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Constrained or CilCode.Tailcall or CilCode.Readonly
            or CilCode.Volatile or CilCode.Unaligned;
    }

    private static bool Widenable(MethodDefinition method, HashSet<MethodDefinition> refused)
    {
        return method.CilMethodBody is not null
               && method.Signature is not null
               && !refused.Contains(method)
               && !method.IsVirtual
               && !method.IsAbstract
               && !method.IsConstructor
               && !method.IsSpecialName
               && method.GenericParameters.Count == 0
               && method.DeclaringType?.GenericParameters.Count == 0
               && method.ImplementationMap is null;
    }

    private static TypeSignature ChooseType(ModuleDefinition module, Random draw)
    {
        return draw.Next(4) switch
        {
            0 => module.CorLibTypeFactory.Int32,
            1 => module.CorLibTypeFactory.Int64,
            2 => module.CorLibTypeFactory.Byte,
            _ => module.CorLibTypeFactory.Boolean
        };
    }

    private static void Grow(MethodDefinition method, IReadOnlyList<TypeSignature> chosen)
    {
        foreach (var one in chosen) method.Signature!.ParameterTypes.Add(one);

        method.Parameters.PullUpdatesFromMethodSignature();
    }

    private static void Push(
        CilMethodBody body, CilInstruction call, IReadOnlyList<TypeSignature> chosen, Random draw,
        bool splitting, TypeSignature? unmasked)
    {
        var at = body.Instructions.IndexOf(call);
        if (at < 0) return;

        var opCode = call.OpCode;
        var operand = call.Operand;

        // One instruction that can be repeated for each chosen value. It is used once to fold into what the callee
        // recombines and once to pass the value.
        List<CilInstruction> loads = [];
        for (var one = 0; one < chosen.Count; one++) loads.Add(PickOperand(body, chosen[one], draw));

        call.OpCode = loads[0].OpCode;
        call.Operand = loads[0].Operand;

        var after = at + 1;

        // The argument the callee recombines is on top of the stack. It is split without dividing the instructions that
        // pushed it. Every share folds into it and then every share is passed as its own argument.
        if (splitting)
        {
            body.Instructions.Insert(after++, new CilInstruction(CilOpCodes.Xor));
            for (var one = 1; one < loads.Count; one++)
            {
                body.Instructions.Insert(after++, Copy(loads[one]));
                body.Instructions.Insert(after++, new CilInstruction(CilOpCodes.Xor));
            }

            foreach (var load in loads) body.Instructions.Insert(after++, Copy(load));
        }
        else
        {
            for (var one = 1; one < loads.Count; one++)
                body.Instructions.Insert(after++, Copy(loads[one]));
        }

        body.Instructions.Insert(after++, new CilInstruction(opCode, operand));

        // The callee returns a result masked by every value it was passed. The same values remove the mask here and
        // therefore no parameter can be dropped.
        if (unmasked is null) return;

        foreach (var load in loads)
        {
            body.Instructions.Insert(after++, Copy(load));
            body.Instructions.Insert(after++, new CilInstruction(CilOpCodes.Xor));
        }

        // A chosen value may be wider than the result. The XOR then leaves high bits that are cut off to the width of
        // the callee's result.
        if (Narrowing(unmasked) is { } narrow)
            body.Instructions.Insert(after, new CilInstruction(narrow));
    }

    private static CilOpCode? Narrowing(TypeSignature type)
    {
        return type.ElementType switch
        {
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I1 => CilOpCodes.Conv_I1,
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U1 => CilOpCodes.Conv_U1,
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I2 => CilOpCodes.Conv_I2,
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U2 => CilOpCodes.Conv_U2,
            _ => null
        };
    }

    private static CilInstruction Copy(CilInstruction load)
    {
        return new CilInstruction(load.OpCode, load.Operand);
    }

    private static TypeSignature Shared(ModuleDefinition module, TypeSignature combined, Random draw)
    {
        var signed = draw.Next(2) == 0;
        var factory = module.CorLibTypeFactory;

        return combined.ElementType switch
        {
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I1
                or AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U1 =>
                signed ? factory.SByte : factory.Byte,
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I2
                or AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U2 =>
                signed ? factory.Int16 : factory.UInt16,
            AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I8
                or AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U8 =>
                signed ? factory.Int64 : factory.UInt64,
            _ => signed ? factory.Int32 : factory.UInt32
        };
    }

    private static CilInstruction PickOperand(CilMethodBody body, TypeSignature chosen, Random draw)
    {
        List<Parameter> holding = [];
        if (body.Owner is { } caller)
            foreach (var parameter in caller.Parameters)
                if (parameter.ParameterType?.ElementType == chosen.ElementType)
                    holding.Add(parameter);

        return holding.Count > 0
            ? new CilInstruction(CilOpCodes.Ldarg, holding[draw.Next(holding.Count)])
            : new CilInstruction(Loading(chosen), Loaded(chosen, draw));
    }

    private static CilOpCode Loading(TypeSignature chosen)
    {
        return chosen.ElementType is AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I8
            or AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U8
            ? CilOpCodes.Ldc_I8
            : CilOpCodes.Ldc_I4;
    }

    private static object Loaded(TypeSignature chosen, Random draw)
    {
        switch (chosen.ElementType)
        {
            case AsmResolver.PE.DotNet.Metadata.Tables.ElementType.I8:
            case AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U8:
                return draw.NextInt64();
            case AsmResolver.PE.DotNet.Metadata.Tables.ElementType.U1:
                return draw.Next(256);
            case AsmResolver.PE.DotNet.Metadata.Tables.ElementType.Boolean:
                return draw.Next(2);
            default:
                return draw.Next();
        }
    }
}
