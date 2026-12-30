using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the method body that chooses one permutation from the build seed.</summary>
internal static class OrderEmitter
{
    public static void RewriteLanes(
        ModuleDefinition target, MethodDefinition made,
        IMethodDescriptor canonical, IMethodDescriptor mix, IMethodDescriptor constructed)
    {
        var number = target.CorLibTypeFactory.Int32;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var seed = made.Parameters[0];
        var places = (LaneLayout.WordWidth - LaneLayout.FirstFieldBit) / LaneLayout.ByteWidth;

        var slots = new CilLocalVariable(number.MakeSzArrayType());
        var at = new CilLocalVariable(number);
        var with = new CilLocalVariable(number);
        var held = new CilLocalVariable(number);
        var state = new CilLocalVariable(target.CorLibTypeFactory.UInt64);
        foreach (var local in (CilLocalVariable[])[slots, at, with, held, state])
            body.LocalVariables.Add(local);

        var chosen = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Brtrue, chosen.CreateLabel());
        il.Add(CilOpCodes.Call, canonical);
        il.Add(CilOpCodes.Ret);
        il.Add(chosen);

        il.Add(CilOpCodes.Ldc_I4, places);
        il.Add(CilOpCodes.Newarr, number.Type);
        il.Add(CilOpCodes.Stloc, slots);

        EmitLoop(il, at, places, () =>
        {
            il.Add(CilOpCodes.Ldloc, slots);
            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Ldc_I4, LaneLayout.FirstFieldBit);
            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Ldc_I4, LaneLayout.ByteWidth);
            il.Add(CilOpCodes.Mul);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Stelem_I4);
        });

        // The domain keeps this layout's stream apart from the others.
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)LaneLayout.Domain));
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Stloc, state);

        Walk(il, at, places, state, seed, mix, slots, with, held);

        for (var place = 0; place < 5; place++)
        {
            il.Add(CilOpCodes.Ldloc, slots);
            il.Add(CilOpCodes.Ldc_I4, place);
            il.Add(CilOpCodes.Ldelem_I4);
        }

        il.Add(CilOpCodes.Newobj, constructed);
        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    private static void Walk(
        CilInstructionCollection il, CilLocalVariable at, int places, CilLocalVariable state,
        AsmResolver.DotNet.Collections.Parameter seed, IMethodDescriptor mix,
        CilLocalVariable slots, CilLocalVariable with, CilLocalVariable held)
    {
        il.Add(CilOpCodes.Ldc_I4, places - 1);
        il.Add(CilOpCodes.Stloc, at);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldloc, state);
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Call, mix);
        il.Add(CilOpCodes.Stloc, state);

        il.Add(CilOpCodes.Ldloc, state);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Rem_Un);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, with);

        il.Add(CilOpCodes.Ldloc, slots);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Stloc, held);

        il.Add(CilOpCodes.Ldloc, slots);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, slots);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Stelem_I4);

        il.Add(CilOpCodes.Ldloc, slots);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Stelem_I4);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Bgt, top.CreateLabel());
    }

    public static void RewriteTable(
        ModuleDefinition target, MethodDefinition made, IMethodDescriptor advance, int width)
    {
        var number = target.CorLibTypeFactory.Int32;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var state = made.Parameters[0];
        var seed = made.Parameters[1];

        var table = new CilLocalVariable(target.CorLibTypeFactory.Byte.MakeSzArrayType());
        var at = new CilLocalVariable(number);
        var with = new CilLocalVariable(number);
        var held = new CilLocalVariable(number);
        var rolling = new CilLocalVariable(target.CorLibTypeFactory.UInt64);
        foreach (var local in (CilLocalVariable[])[table, at, with, held, rolling])
            body.LocalVariables.Add(local);

        il.Add(CilOpCodes.Ldc_I4, width);
        il.Add(CilOpCodes.Newarr, target.CorLibTypeFactory.Byte.Type);
        il.Add(CilOpCodes.Stloc, table);

        EmitLoop(il, at, width, () =>
        {
            il.Add(CilOpCodes.Ldloc, table);
            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Conv_U1);
            il.Add(CilOpCodes.Stelem_I1);
        });

        il.Add(CilOpCodes.Ldarg, state);
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Call, advance);
        il.Add(CilOpCodes.Stloc, rolling);

        il.Add(CilOpCodes.Ldc_I4, width - 1);
        il.Add(CilOpCodes.Stloc, at);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldloc, rolling);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Rem_Un);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, with);

        il.Add(CilOpCodes.Ldloc, table);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldelem_U1);
        il.Add(CilOpCodes.Stloc, held);

        il.Add(CilOpCodes.Ldloc, table);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, table);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldelem_U1);
        il.Add(CilOpCodes.Stelem_I1);

        il.Add(CilOpCodes.Ldloc, table);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Stelem_I1);

        il.Add(CilOpCodes.Ldloc, rolling);
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Call, advance);
        il.Add(CilOpCodes.Stloc, rolling);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Bgt, top.CreateLabel());

        il.Add(CilOpCodes.Ldloc, table);
        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    private static void EmitLoop(
        CilInstructionCollection il, CilLocalVariable at, int bound, Action step)
    {
        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        step();
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4, bound);
        il.Add(CilOpCodes.Blt, top.CreateLabel());
    }

    /// <summary>Rewrites the routine that shuffles a run of numbers into a chosen order.</summary>
    public static void Rewrite(
        ModuleDefinition target, MethodDefinition made, IMethodDescriptor inOrder, IMethodDescriptor mix)
    {
        var number = target.CorLibTypeFactory.Int32;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var many = made.Parameters[0];
        var seed = made.Parameters[1];
        var state = made.Parameters[2];

        var order = new CilLocalVariable(number.MakeSzArrayType());
        var at = new CilLocalVariable(number);
        var with = new CilLocalVariable(number);
        var held = new CilLocalVariable(number);
        foreach (var local in (CilLocalVariable[])[order, at, with, held])
            body.LocalVariables.Add(local);

        il.Add(CilOpCodes.Ldarg, many);
        il.Add(CilOpCodes.Call, inOrder);
        il.Add(CilOpCodes.Stloc, order);

        // The walk starts at the last element because a forward pass over a shrinking choice cannot reach every order.
        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, at);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);

        // The state is passed by reference and a second shuffle continues where the first stopped.
        il.Add(CilOpCodes.Ldarg, state);
        il.Add(CilOpCodes.Ldarg, state);
        il.Add(CilOpCodes.Ldind_I8);
        il.Add(CilOpCodes.Ldarg, seed);
        il.Add(CilOpCodes.Call, mix);
        il.Add(CilOpCodes.Stind_I8);

        il.Add(CilOpCodes.Ldarg, state);
        il.Add(CilOpCodes.Ldind_I8);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Rem_Un);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, with);

        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Stloc, held);

        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Stelem_I4);

        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ldloc, with);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Stelem_I4);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Bgt, top.CreateLabel());

        il.Add(CilOpCodes.Ldloc, order);
        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }
}
