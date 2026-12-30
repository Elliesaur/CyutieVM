using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Compile;

/// <summary>Writes the entry points of an engine that contains the program it runs.</summary>
internal static class EngineEntry
{
    public static void Enter(
        CilInstructionCollection il, IMethodDescriptor entry, EngineApis engine,
        IReadOnlyList<MeaningProgram> lifted, bool hasArguments)
    {
        var at = engine.Enters;
        var started = engine.Entered
            ?? StartProgram(at, lifted)
            ?? throw new NotSupportedException(
                $"This emission wrote no program at position {at} and an entry into the emitted engine cannot tell "
                + "what it receives.");

        AssertEntryArguments(started, hasArguments);
        Words(il, started, engine);

        il.Add(CilOpCodes.Call, entry);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ret);
    }

    /// <summary>Writes a module initializer that only sets up the engine.</summary>
    public static void WriteInitializer(
        CilInstructionCollection il, IMethodDescriptor entry, EngineApis engine,
        IReadOnlyList<MeaningProgram> lifted)
    {
        var at = engine.Enters;
        var started = engine.Entered
                      ?? StartProgram(at, lifted)
                      ?? throw new NotSupportedException(
                          $"This emission wrote no program at position {at} and the initializer that writes the engine "
                          + "before its exports are called has nothing to enter.");

        AssertEntryArguments(started, false);
        Words(il, started, engine);

        il.Add(CilOpCodes.Call, entry);
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ret);
    }

    private static void Words(CilInstructionCollection il, MeaningProgram started, EngineApis engine)
    {
        for (var word = 0; word < started.Parameters.Count; word++)
        {
            if (word < started.Arguments)
            {
                // The runtime passes this argument to the stub. Nothing else declares it.
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Call, RequireIntern(engine));

                continue;
            }

            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Conv_U8);
        }
    }

    private static IMethodDescriptor RequireIntern(EngineApis engine)
    {
        return engine.Intern
               ?? throw new NotSupportedException(
                   "The program the host starts receives a host object but this engine declared no table to number it "
                   + "by.");
    }

    private static void AssertEntryArguments(MeaningProgram started, bool hasArguments)
    {
        if (started.Arguments > 1)
            throw new NotSupportedException(
                $"The program the host starts takes {started.Arguments} arguments but the runtime starts a managed "
                + "entry with only one.");

        if (started.Arguments > 0 == hasArguments) return;

        throw new NotSupportedException(
            $"The program the host starts receives {started.Arguments} arguments but the entry written for it "
            + $"{(hasArguments ? "declares one" : "declares none")}. The two read the entry's signature differently.");
    }

    private static MeaningProgram? StartProgram(int position, IReadOnlyList<MeaningProgram> lifted)
    {
        MeaningProgram? started = null;
        foreach (var program in lifted)
            if (program.Id == position)
                started = program;

        return started;
    }
}
