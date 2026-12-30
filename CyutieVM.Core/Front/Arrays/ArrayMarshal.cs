using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>Copies arrays between the engine and the host for members the host runs.</summary>
internal static class ArrayMarshal
{
    public static bool[]? OutwardBoolean(bool[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<bool>(array.Length);
        IList<bool> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardBoolean(bool[]? array, IList<bool> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static char[]? OutwardChar(char[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<char>(array.Length);
        IList<char> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardChar(char[]? array, IList<char> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static sbyte[]? OutwardSByte(sbyte[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<sbyte>(array.Length);
        IList<sbyte> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardSByte(sbyte[]? array, IList<sbyte> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static byte[]? OutwardByte(byte[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<byte>(array.Length);
        IList<byte> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardByte(byte[]? array, IList<byte> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static short[]? OutwardInt16(short[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<short>(array.Length);
        IList<short> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardInt16(short[]? array, IList<short> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static ushort[]? OutwardUInt16(ushort[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<ushort>(array.Length);
        IList<ushort> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardUInt16(ushort[]? array, IList<ushort> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static int[]? OutwardInt32(int[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<int>(array.Length);
        IList<int> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardInt32(int[]? array, IList<int> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static uint[]? OutwardUInt32(uint[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<uint>(array.Length);
        IList<uint> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardUInt32(uint[]? array, IList<uint> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static long[]? OutwardInt64(long[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<long>(array.Length);
        IList<long> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardInt64(long[]? array, IList<long> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static ulong[]? OutwardUInt64(ulong[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<ulong>(array.Length);
        IList<ulong> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardUInt64(ulong[]? array, IList<ulong> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static float[]? OutwardSingle(float[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<float>(array.Length);
        IList<float> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardSingle(float[]? array, IList<float> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static double[]? OutwardDouble(double[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<double>(array.Length);
        IList<double> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    public static void InwardDouble(double[]? array, IList<double> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static string[]? OutwardString(string[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = GC.AllocateUninitializedArray<string>(array.Length);
        IList<string> list = host;
        for (var at = 0; at < array.Length; at++) list[at] = array[at];

        return host;
    }

    /// <summary>Copies an array of the program's own objects into a list the host makes.</summary>
    public static IList<string>? OutwardListString(string[]? array, bool held)
    {
        if (held || array is null) return array;

        var host = new List<string>(array.Length);
        for (var at = 0; at < array.Length; at++) host.Add(array[at]);

        return host;
    }

    public static void InwardString(string[]? array, IList<string> host, bool held)
    {
        if (held || array is null) return;

        for (var at = 0; at < array.Length; at++) array[at] = host[at];
    }

    public static bool[]? FromHostBoolean(IList<bool>? host, bool held)
    {
        if (!held) return Unsafe.As<bool[]>(host);
        if (host is null) return null;

        var array = new bool[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostBoolean(bool[]? array, IList<bool>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static char[]? FromHostChar(IList<char>? host, bool held)
    {
        if (!held) return Unsafe.As<char[]>(host);
        if (host is null) return null;

        var array = new char[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostChar(char[]? array, IList<char>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static sbyte[]? FromHostSByte(IList<sbyte>? host, bool held)
    {
        if (!held) return Unsafe.As<sbyte[]>(host);
        if (host is null) return null;

        var array = new sbyte[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostSByte(sbyte[]? array, IList<sbyte>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static byte[]? FromHostByte(IList<byte>? host, bool held)
    {
        if (!held) return Unsafe.As<byte[]>(host);
        if (host is null) return null;

        var array = new byte[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostByte(byte[]? array, IList<byte>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static short[]? FromHostInt16(IList<short>? host, bool held)
    {
        if (!held) return Unsafe.As<short[]>(host);
        if (host is null) return null;

        var array = new short[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostInt16(short[]? array, IList<short>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static ushort[]? FromHostUInt16(IList<ushort>? host, bool held)
    {
        if (!held) return Unsafe.As<ushort[]>(host);
        if (host is null) return null;

        var array = new ushort[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostUInt16(ushort[]? array, IList<ushort>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static int[]? FromHostInt32(IList<int>? host, bool held)
    {
        if (!held) return Unsafe.As<int[]>(host);
        if (host is null) return null;

        var array = new int[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostInt32(int[]? array, IList<int>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static uint[]? FromHostUInt32(IList<uint>? host, bool held)
    {
        if (!held) return Unsafe.As<uint[]>(host);
        if (host is null) return null;

        var array = new uint[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostUInt32(uint[]? array, IList<uint>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static long[]? FromHostInt64(IList<long>? host, bool held)
    {
        if (!held) return Unsafe.As<long[]>(host);
        if (host is null) return null;

        var array = new long[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostInt64(long[]? array, IList<long>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static ulong[]? FromHostUInt64(IList<ulong>? host, bool held)
    {
        if (!held) return Unsafe.As<ulong[]>(host);
        if (host is null) return null;

        var array = new ulong[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostUInt64(ulong[]? array, IList<ulong>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static float[]? FromHostSingle(IList<float>? host, bool held)
    {
        if (!held) return Unsafe.As<float[]>(host);
        if (host is null) return null;

        var array = new float[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostSingle(float[]? array, IList<float>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static double[]? FromHostDouble(IList<double>? host, bool held)
    {
        if (!held) return Unsafe.As<double[]>(host);
        if (host is null) return null;

        var array = new double[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostDouble(double[]? array, IList<double>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }

    public static string[]? FromHostString(IList<string>? host, bool held)
    {
        if (!held) return Unsafe.As<string[]>(host);
        if (host is null) return null;

        var array = new string[host.Count];
        for (var at = 0; at < array.Length; at++) array[at] = host[at];

        return array;
    }

    public static void ToHostString(string[]? array, IList<string>? host, bool held)
    {
        if (!held || array is null || host is null) return;

        for (var at = 0; at < array.Length; at++) host[at] = array[at];
    }
}
