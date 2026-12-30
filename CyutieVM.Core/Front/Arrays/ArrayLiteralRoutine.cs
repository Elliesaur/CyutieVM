using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Copies a run of cells stored in the program's memory into an array.</summary>
internal static class ArrayLiteralRoutine
{
    public static void PutInto(long[] array, long source)
    {
        for (var at = 0; at < array.Length; at++) array[at] = Mem.Peek(source + at);
    }
}
