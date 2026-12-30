namespace CyutieVM.Core;

/// <summary>The numbers of a protection run.</summary>
public sealed class ProtectionReport
{
    internal ProtectionReport(
        int methodsVirtualized,
        int methodsRefused,
        int methodsUnselected,
        int bytecodeSize,
        int secretRegions,
        SecretStrength? secretStrength,
        int engineTypes,
        IReadOnlyList<string> engineServes,
        int engineHostCalls,
        int engineHostCallsResolved,
        IReadOnlyList<string> engineHostCallRefusals,
        int engineCallEntries,
        ProtectionExposure exposure)
    {
        MethodsVirtualized = methodsVirtualized;
        MethodsRefused = methodsRefused;
        MethodsUnselected = methodsUnselected;
        BytecodeSize = bytecodeSize;
        SecretRegions = secretRegions;
        SecretStrength = secretStrength;
        EngineTypes = engineTypes;
        EngineServes = engineServes;
        EngineHostCalls = engineHostCalls;
        EngineHostCallsResolved = engineHostCallsResolved;
        EngineHostCallRefusals = engineHostCallRefusals;
        EngineCallEntries = engineCallEntries;
        Exposure = exposure;
    }

    /// <summary>Gets how many methods run on the machine.</summary>
    public int MethodsVirtualized { get; }

    /// <summary>Gets how many methods ship as renamed CLR code that a decompiler can still read.</summary>
    public int MethodsRefused { get; }

    /// <summary>Gets how many methods outside the caller's selection ship as renamed CLR code.</summary>
    public int MethodsUnselected { get; }

    /// <summary>Gets how many bytes the protected program's blob takes.</summary>
    public int BytecodeSize { get; }

    /// <summary>Gets how many regions of the blob depend on a key derived from a secret.</summary>
    public int SecretRegions { get; }

    /// <summary>Gets the strength of the secret given to this build. It is <c>null</c> without one.</summary>
    public SecretStrength? SecretStrength { get; }

    /// <summary>Gets how many types the generated engine added to the artifact. Zero means it wrote none.</summary>
    public int EngineTypes { get; }

    /// <summary>Gets the requirements of this build's engine and the form chosen for each.</summary>
    public IReadOnlyList<string> EngineServes { get; }

    /// <summary>Gets how many host calls the generated engine declares.</summary>
    public int EngineHostCalls { get; }

    /// <summary>Gets how many of those host calls have a callee that responds.</summary>
    public int EngineHostCallsResolved { get; }

    /// <summary>Gets each reason for refusing a callee and the number of host calls refused for it.</summary>
    public IReadOnlyList<string> EngineHostCallRefusals { get; }

    /// <summary>Gets how many entries the generated engine declares over its host calls.</summary>
    public int EngineCallEntries { get; }

    /// <summary>Gets how many separate readings of the finished assembly the engine makes.</summary>
    public int ImageReaders { get; internal init; }

    /// <summary>
    ///     Gets how many of those readings keep the engine running with wrong numbers after the assembly was changed.
    /// </summary>
    public int QuietImageReaders { get; internal init; }

    /// <summary>Gets how many routines compute their numbers at run time from what they find then.</summary>
    public int LateRoutines { get; internal init; }

    /// <summary>Gets how many loops of the program have a fixed count and were written out without a loop.</summary>
    public int LoopsUnrolled { get; internal init; }

    /// <summary>Gets how many loops of the program were written several times in a row.</summary>
    public int LoopsCopied { get; internal init; }

    /// <summary>Gets how many places of the program pick one of several copies of the same code at run time.</summary>
    public int Paths { get; internal init; }

    /// <summary>
    ///     Gets how many places of the engine form a value of the program that is hidden everywhere else.
    /// </summary>
    public int FormedValues { get; internal init; }

    /// <summary>Gets what the program still shows as CLR code and what it calls in the framework.</summary>
    public ProtectionExposure Exposure { get; }
}
