using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;

namespace CyutieVM.Core.Generate.Providers.Store;

internal static class CellArrays
{
    private const string Count = "cell-arrays";

    public static FormParameters Sized(
        FormParameters parameters, PortDivision division, IExtentAndLifetimeForm extent, FormParameters granted)
    {
        var storages = division.CellStorages;
        var stated = parameters.WithNumber(Count, storages.Count);
        for (var array = 0; array < storages.Count; array++)
        {
            long widest = 0;
            foreach (var lifetime in division.CellClasses)
            {
                if (division.StorageOfClass(lifetime) != storages[array]) continue;

                widest = Math.Max(widest, extent.AddressOf(lifetime, extent.Bound(lifetime, granted) - 1, granted) + 1);
            }

            if (widest > Extents.AddressLimit)
                throw new FormCompositionException(
                    $"The Store form keeps cells up to address {widest} but one run is indexed by "
                    + $"{Extents.AddressLimit} locations.");

            stated = stated.WithNumber(SizeOf(array), widest);
        }

        return stated;
    }

    public static IReadOnlyList<ApiState> Declared(IEngineTarget target, FormParameters parameters)
    {
        List<ApiState> arrays = [];
        for (var array = 0; array < parameters.Number(Count); array++)
            arrays.Add(target.DeclareExtent($"cells{array}", WordMasks.Word, (int)parameters.Number(SizeOf(array))));

        return arrays;
    }

    public static ApiState? Of(IReadOnlyList<ApiState> arrays, PortDivision division, LifetimeClass lifetime)
    {
        return division.ArrayOfClass(lifetime) is { } array ? arrays[array] : null;
    }

    public static ApiState ArrayFor(
        IReadOnlyList<ApiState> arrays, IStoreForm store, LifetimeClass lifetime, FormParameters parameters)
    {
        return store.ArrayOf(lifetime, parameters) is { } array
            ? arrays[array]
            : throw new EmissionException(
                $"The Store form '{store.Form}' has no cells of the {StoredClasses.Named(lifetime)} class.");
    }

    public static ApiState? Of(IReadOnlyList<ApiState> arrays, PortDivision division, int port)
    {
        return division.ArrayOfPort(port) is { } array ? arrays[array] : null;
    }

    public static ApiState Reached(ApiState? array)
    {
        return array ?? throw new EmissionException("A port that has cells must reach an array.");
    }

    private static string SizeOf(int array)
    {
        return $"cells-in-array-{array}";
    }
}
