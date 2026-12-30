using AsmResolver.DotNet;
using CyutieVM.Core.Compile;

namespace CyutieVM.Core;

/// <summary>What a protected program still shows as CLR code and what it calls in the framework.</summary>
public sealed class ProtectionExposure
{
    private ProtectionExposure(
        int keptMethods, int keptBytes, int hostShims, int hostShimBytes, int heldWritten, int heldCompilerMade,
        int heldAdded, int hostMembers, int hostTypes)
    {
        KeptMethods = keptMethods;
        KeptBytes = keptBytes;
        HostShims = hostShims;
        HostShimBytes = hostShimBytes;
        HeldWritten = heldWritten;
        HeldCompilerMade = heldCompilerMade;
        HeldAdded = heldAdded;
        HostMembers = hostMembers;
        HostTypes = hostTypes;
    }

    /// <summary>Gets how many of the program's own methods ship as CLR code.</summary>
    public int KeptMethods { get; }

    /// <summary>Gets the size in bytes of the IL those methods ship.</summary>
    public int KeptBytes { get; }

    /// <summary>Gets how many CLR methods the build added for the host to run.</summary>
    public int HostShims { get; }

    /// <summary>Gets the size in bytes of the IL those methods ship.</summary>
    public int HostShimBytes { get; }

    /// <summary>Gets how many classes declared in the source ship as CLR types for the host.</summary>
    public int HeldWritten { get; }

    /// <summary>Gets how many compiler generated classes ship as CLR types for the host.</summary>
    public int HeldCompilerMade { get; }

    /// <summary>Gets how many types added by this build ship as CLR types for the host.</summary>
    public int HeldAdded { get; }

    /// <summary>Gets how many distinct framework members the engine calls.</summary>
    public int HostMembers { get; }

    /// <summary>Gets how many distinct framework types the engine tests a reference against.</summary>
    public int HostTypes { get; }

    internal static ProtectionExposure Of(ProtectedProgram program, IReadOnlyCollection<MethodDefinition> kept)
    {
        return new ProtectionExposure(
            kept.Count,
            kept.Sum(CodeSize),
            program.HostShims.Count,
            program.HostShims.Sum(CodeSize),
            program.Held.Written,
            program.Held.CompilerMade,
            program.Held.Added,
            program.Externals.Calls.Count,
            program.Externals.Types.Count);
    }

    private static int CodeSize(MethodDefinition method)
    {
        return method.CilMethodBody?.Instructions.Sum(instruction => instruction.Size) ?? 0;
    }
}
