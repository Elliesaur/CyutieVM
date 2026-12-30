namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Calls a service from a program running one level down.</summary>
public static class Bridge
{
    /// <summary>Performs a host call on behalf of the program one level down.</summary>
    /// <param name="index">The host call that program asked for.</param>
    /// <param name="registers">Where its register file starts in memory.</param>
    /// <param name="argumentBase">The register its arguments start at.</param>
    /// <returns>The host call's result.</returns>
    /// <exception cref="NotSupportedException">Occurs whenever this is reached as ordinary IL.</exception>
    public static long Cross(long index, long registers, long argumentBase)
    {
        throw new NotSupportedException(
            $"Bridge.Cross({index}, {registers}, {argumentBase}) ran as ordinary IL. It is a host call the host serves "
            + "and reaching this body means no host was listening.");
    }

    /// <summary>Requests that the region containing a position be written into its program's image.</summary>
    /// <param name="image">Where that program's image starts.</param>
    /// <param name="position">The instruction control has reached.</param>
    /// <returns>
    ///     The first instruction of the region in the high half and one past its last in the low half. A negative
    ///     number if no region contains the position.
    /// </returns>
    /// <exception cref="NotSupportedException">Occurs whenever this is reached as ordinary IL.</exception>
    public static long Fetch(long image, long position)
    {
        throw new NotSupportedException(
            $"Bridge.Fetch({image}, {position}) ran as ordinary IL. It is a host call the host serves and reaching this "
            + "body means no host was listening.");
    }
}
