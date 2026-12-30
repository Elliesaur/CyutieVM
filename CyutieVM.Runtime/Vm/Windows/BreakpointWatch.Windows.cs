namespace CyutieVM.Core.Vm;

public static unsafe partial class BreakpointWatch
{
    private const string Registers = "GetThreadContext";

    /// <summary>The pseudo handle of the calling thread.</summary>
    private const nint OwnThread = -2;

    /// <summary>The size of a thread context in words. It must start at a multiple of two words.</summary>
    private const int Told = 154;

    /// <summary>The word that selects the requested part of the context and the flag of the breakpoint part.</summary>
    private const int PartAt = 6;
    private const int Watching = 0x100010;

    /// <summary>The positions of the breakpoint addresses and control bits and the mask of the enable bits.</summary>
    private const int AddressesAt = 9;
    private const int BitsAt = 14;
    private const int AreOn = 0xFF;

    // Any debugger of the process can set them at any time and they cannot be reserved.
    private static bool AreFree()
    {
        var held = stackalloc long[Told + 1];
        var told = (long*)(((nint)held + sizeof(long)) & ~(2 * sizeof(long) - 1));
        new Span<long>(told, Told).Clear();
        *(int*)(told + PartAt) = Watching;
        var asks = (delegate* unmanaged<nint, long*, int>)WindowsFunctions.Find(Registers);
        if (asks(OwnThread, told) == 0 || (told[BitsAt] & AreOn) != 0) return Lose();

        for (var one = 0; one < Slots; one++)
            if (told[AddressesAt + one] != 0)
                return Lose();

        return true;
    }
}
