using System.Runtime.CompilerServices;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Stores the type numbers of delegate creations and type tests.</summary>
internal static class DelegateTypeNumbers
{
    private static readonly ConditionalWeakTable<CilInstruction, TypeNumber> Creations = new();
    private static readonly ConditionalWeakTable<CilInstruction, TypeNumber> Tests = new();

    public static void RecordNumber(CilInstruction creation, int number)
    {
        Creations.AddOrUpdate(creation, new TypeNumber(number, false));
    }

    public static bool TryGetNumber(CilInstruction creation, out int number)
    {
        var found = Creations.TryGetValue(creation, out var mark);
        number = mark?.Number ?? 0;

        return found;
    }

    public static void NoteTested(CilInstruction test, int number, bool mixed)
    {
        Tests.AddOrUpdate(test, new TypeNumber(number, mixed));
    }

    /// <summary>Returns the type number of a recorded type test and whether its value may belong to the host.</summary>
    public static bool TryTested(CilInstruction test, out int number, out bool mixed)
    {
        var found = Tests.TryGetValue(test, out var mark);
        number = mark?.Number ?? 0;
        mixed = mark?.Mixed ?? false;

        return found;
    }

    private sealed class TypeNumber
    {
        public TypeNumber(int number, bool mixed)
        {
            Number = number;
            Mixed = mixed;
        }

        public int Number { get; }

        public bool Mixed { get; }
    }
}
