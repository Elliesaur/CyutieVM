using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>Writes bodies of a shape that readers recurse through or take too long over.</summary>
internal static class BodyShapes
{
    private const int Branches = 5000;
    private const int Calls = 30000;
    private const int CopiedCalls = 3000;
    private const int Handlers = 4000;
    private const byte LocalSignatureKind = 0x07;
    private const int Locals = 30000;
    private const int Loops = 20000;
    private const int Numbers = 20000;
    private const int NumbersOfPart = 200;
    private const int Operators = 20000;

    /// <summary>
    ///     A recursive decompiler runs out of stack at half as many. The runtime's compile time grows with the square
    ///     of the number.
    /// </summary>
    private const int Prefixes = 4000;

    public static void WriteOperators(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarg_0);
        for (var at = 0; at < Operators; at += 2) code.Write(CilCode.Not, CilCode.Neg);

        code.Write(CilCode.Ret);
    }

    /// <summary>Returns what the method of <see cref="WriteOperators" /> does. Every two operators add one.</summary>
    public static long CountOperators(long value)
    {
        return unchecked(value + (Operators / 2));
    }

    /// <summary>
    ///     Writes a long sum split by calls that never run. A cleaner that removes the calls leaves a decompiler one
    ///     huge sum.
    /// </summary>
    public static void WriteSplitSum(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarg_0);
        for (var at = 1; at <= Numbers; at++)
        {
            code.Write(CilCode.Ldarg_0, CilCode.Add);
            if (at % NumbersOfPart != 0) continue;

            code.Write(CilCode.Ldc_I4_0);
            var over = code.WriteBranch(CilCode.Brfalse);
            code.Write(CilCode.Dup).Write(CilCode.Call, method).Write(CilCode.Pop);
            code.SetTarget(over);
        }

        code.Write(CilCode.Ret);
    }

    /// <summary>Returns what the method of <see cref="WriteSplitSum" /> does.</summary>
    public static long CountSplitSum(long value)
    {
        return unchecked(value * (Numbers + 1));
    }

    /// <summary>Writes one load behind a great many prefixes that all say the same.</summary>
    public static void WritePrefixes(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarga_S).Write(CilCode.Nop).Write(CilCode.Conv_U);
        for (var at = 0; at < Prefixes; at++) code.Write(CilCode.Volatile);

        code.Write(CilCode.Ldind_I8, CilCode.Not, CilCode.Ret);
    }

    public static void WriteLocals(CodeWriter code, ImageEditor image, int method)
    {
        byte[] signature =
        [
            LocalSignatureKind, .. ImageEditor.Compress(Locals),
            .. Enumerable.Repeat((byte)ElementType.I8, Locals)
        ];
        code.Locals = new MetadataToken(
            TableIndex.StandAloneSig, image.Add(new StandAloneSignatureRow(image.AddBlob(signature))));
        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>Writes deeply nested calls.</summary>
    public static void WriteCalls(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarg_0);
        for (var at = 0; at < Calls; at++) code.Write(CilCode.Call, method);

        code.Write(CilCode.Ret);
    }

    /// <summary>Writes conditions in a row that all leave to the same place.</summary>
    public static void WriteBranches(CodeWriter code, ImageEditor image, int method)
    {
        List<int> branches = [];
        for (var at = 0; at < Branches; at++)
        {
            code.Write(CilCode.Ldarg_0).Write(CilCode.Call, method);
            branches.Add(code.WriteBranch(CilCode.Brfalse));
        }

        branches.ForEach(code.SetTarget);
        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>Writes a switch whose count of targets brings a reader back to where it was.</summary>
    public static void WriteNegativeSwitch(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarg_0, CilCode.Nop, CilCode.Nop).Write(CilCode.Switch, -2);
        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>
    ///     Writes a long block with a switch at its end that many others jump to. A cleaner that copies the block into
    ///     each of them never ends.
    /// </summary>
    public static void WriteCopiedSwitch(CodeWriter code, ImageEditor image, int method)
    {
        code.Locals = new MetadataToken(
            TableIndex.StandAloneSig, image.Add(new StandAloneSignatureRow(image.AddBlob([0x07, 0x01, 0x08]))));

        // The engine passes a number past every target and the method goes straight to its end.
        code.Write(CilCode.Ldarg_0, CilCode.Conv_U4);
        var first = code.WriteSwitch(CopiedCalls);
        code.Write(CilCode.Ldarg_0, CilCode.Not, CilCode.Ret);
        List<int> branches = [];
        for (var at = 0; at < CopiedCalls; at++)
        {
            code.SetTarget(first, at);
            code.Write(CilCode.Ldc_I4, at % 3).Write(CilCode.Stloc_0);
            branches.Add(code.WriteBranch(CilCode.Br));
        }

        branches.ForEach(code.SetTarget);
        code.Write(CilCode.Ldloc_0, CilCode.Pop);
        for (var at = 0; at < CopiedCalls; at++)
            code.Write(CilCode.Ldarg_0).Write(CilCode.Call, method).Write(CilCode.Pop);

        code.Write(CilCode.Ldloc_0);
        var last = code.WriteSwitch(3);
        for (var at = 0; at < 3; at++)
        {
            code.SetTarget(last, at);
            code.Write(CilCode.Ldarg_0, CilCode.Ret);
        }
    }

    public static void WriteLoops(CodeWriter code, ImageEditor image, int method)
    {
        Stack<int> starts = [];
        for (var at = 0; at < Loops; at++)
        {
            starts.Push(code.Position);
            code.Write(CilCode.Ldarg_0, CilCode.Pop);
        }

        while (starts.TryPop(out var start)) code.Write(CilCode.Ldarg_0).WriteBranch(CilCode.Brtrue, start);

        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>Writes nested protected regions.</summary>
    public static void WriteHandlers(CodeWriter code, ImageEditor image, int method)
    {
        var type = new MetadataToken(TableIndex.TypeRef, image.AddCoreType("System", nameof(Object)));
        Stack<int> starts = [];
        for (var at = 0; at < Handlers; at++)
        {
            starts.Push(code.Position);
            code.Write(CilCode.Ldarg_0, CilCode.Pop);
        }

        while (starts.TryPop(out var start)) WriteCatch(code, start, type);

        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>
    ///     Writes a handler that is the last instruction of the method and nothing else. A reader that measures it to
    ///     the start of that instruction finds it empty and leaves it out.
    /// </summary>
    public static void WriteLastHandler(CodeWriter code, ImageEditor image, int method)
    {
        var type = new MetadataToken(TableIndex.TypeRef, image.AddCoreType("System", nameof(Object)));
        var throws = code.WriteBranch(CilCode.Br);
        var caught = code.Position;
        code.Write(CilCode.Ldarg_0, CilCode.Not, CilCode.Ret);
        code.SetTarget(throws);
        var start = code.Position;
        code.Write(CilCode.Ldnull, CilCode.Throw);
        var handler = code.Position;
        code.WriteBranch(CilCode.Leave, caught);
        code.AddCatch(start, handler, code.Position, type);
    }

    /// <summary>
    ///     Writes a handler in a kind of table the runtime ignores. A reader shows it as one that runs. A library that
    ///     saves the file writes the usual kind and then it does run.
    /// </summary>
    public static void WriteSleepingHandler(CodeWriter code, ImageEditor image, int method)
    {
        code.Locals = new MetadataToken(
            TableIndex.StandAloneSig, image.Add(new StandAloneSignatureRow(image.AddBlob([0x07, 0x01, 0x0A]))));
        code.HidesClauses = true;

        code.Write(CilCode.Ldarg_0, CilCode.Stloc_0);
        var start = code.Position;
        var leave = code.WriteBranch(CilCode.Leave);
        var handler = code.Position;
        code.Write(CilCode.Ldloc_0, CilCode.Ldarg_0, CilCode.Add, CilCode.Stloc_0, CilCode.Endfinally);
        code.AddFinally(start, handler, code.Position);
        code.SetTarget(leave);
        code.Write(CilCode.Ldloc_0, CilCode.Not, CilCode.Ret);
    }

    /// <summary>Writes a handler for a type made of itself.</summary>
    public static void WriteLoopingHandler(CodeWriter code, ImageEditor image, int method)
    {
        var row = (uint)image.Rows<TypeSpecificationRow>().Count + 1;
        image.AddTypeSpecification([0x1D, 0x20, .. image.EncodeType(TableIndex.TypeSpec, row), 0x08]);

        code.Write(CilCode.Ldarg_0, CilCode.Pop);
        WriteCatch(code, 0, new MetadataToken(TableIndex.TypeSpec, row));
        code.Write(CilCode.Ldarg_0, CilCode.Ret);
    }

    /// <summary>Writes a call to a member that does not exist.</summary>
    public static void WriteMissingCall(CodeWriter code, ImageEditor image, int method)
    {
        code.Write(CilCode.Ldarg_0)
            .Write(CilCode.Call, new MetadataToken(TableIndex.MemberRef, 0xFFFFFF).ToInt32())
            .Write(CilCode.Ret);
    }

    private static void WriteCatch(CodeWriter code, int start, MetadataToken type)
    {
        var body = code.WriteBranch(CilCode.Leave);
        var handler = code.Position;
        code.Write(CilCode.Pop);
        var caught = code.WriteBranch(CilCode.Leave);
        code.AddCatch(start, handler, code.Position, type);
        code.SetTarget(body);
        code.SetTarget(caught);
    }
}
