using System.Runtime.InteropServices;
using AsmResolver.DotNet;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Vm;
using Xunit;

namespace CyutieVM.Tests;

// One of these loads assemblies while the other lists them.
[Collection("Loaded assemblies")]
public sealed class RuntimeWatchTests
{
    private const ulong Hash = 0x0123456789ABCDEF;

    // Two registers on the stack leave it eight bytes out of line. The helper follows the method.
    private const string CallOutOfLine = "4157534889F8E8040000005B415FC3";

    [Fact]
    public void AssembliesNobodyNamedAreFound()
    {
        Assert.NotEqual(RuntimeWatch.Mix(Hash, 0), RuntimeWatch.Loaded(Hash, []));
    }

    [Fact]
    public void NamedAssembliesAreExpected()
    {
        long[] names;
        ulong found;

        // Tests that run at the same time may load an assembly between the list and the check.
        do
        {
            names = [.. AppDomain.CurrentDomain.GetAssemblies().Select(loaded => Named(loaded.GetName().Name!))];
            found = RuntimeWatch.Loaded(Hash, names);
        }
        while (AppDomain.CurrentDomain.GetAssemblies().Length != names.Length);

        Assert.Equal(RuntimeWatch.Mix(Hash, 0), found);
    }

    [Fact]
    public void VariableOfTheStartIsFoundOnceDeleted()
    {
        if (!OperatingSystem.IsLinux()) return;

        const string Variable = "PATH";
        var value = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, null);

            Assert.NotEqual(RuntimeWatch.Mix(Hash, 0), RuntimeWatch.Started(Hash, [Named(Variable)]));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, value);
        }
    }

    [Fact]
    public void UntouchedCodeIsNotOpened()
    {
        var framework = typeof(Environment).GetMethod(nameof(Environment.GetEnvironmentVariables), [])!.MethodHandle;
        var own = typeof(RuntimeWatchTests).GetMethod(nameof(UntouchedCodeIsNotOpened))!.MethodHandle;
        var clean = Enumerable.Range(0, 4).Aggregate(Hash, (hash, _) => RuntimeWatch.Mix(hash, 0));

        Assert.Equal(clean, RuntimeWatch.OpenedOnX64(Hash, framework, own, own, own));
    }

    [Theory]
    [InlineData("E900000010")]
    [InlineData("90E900000010")]
    [InlineData("FCE900000010")]
    [InlineData("F8E900000010")]
    [InlineData("F3900F1F4000E900000010")]
    [InlineData("3EE900000010")]
    [InlineData("F2E900000010")]
    [InlineData("FF2500000000")]
    [InlineData("48FF2500000000")]
    [InlineData("488B0500000000FFE0")]
    [InlineData("49BB010203040506070841FFE3")]
    [InlineData("4885C0E900000010")]
    [InlineData("488D2424E900000010")]
    [InlineData("6801020304C3")]
    [InlineData("CC")]
    [InlineData("EB10")]
    [InlineData("55FCE900000010")]
    [InlineData("5058E900000010")]
    [InlineData("554889E5E900000010")]
    [InlineData("554889E50F84000000100F8500000010")]
    [InlineData("554889E5EB03CCCCCCE900000010")]
    [InlineData("554889E5CC")]
    [InlineData("5548B80102030405060708FFE0")]
    [InlineData("55488D05000000104801C8FFE0")]
    [InlineData("554889E54C891C24C3")]
    [InlineData("4C891C24C3")]
    [InlineData("554C895C24085DC3")]
    [InlineData("55488BDBC3")]
    [InlineData("41FF335DE900000010")]
    [InlineData("488D242441FF33C3")]
    [InlineData("E8020000005DC3488D642408C3")]
    [InlineData("41554157E8020000005DC35589E5E800000000")]
    [InlineData("554157FF15020000005DC30000000000000000")]
    [InlineData("55E8020000005DC3488D642408FFE0")]
    [InlineData("55E8020000005DC3415B4153C3")]
    [InlineData("55E8020000005DC34C891C24C3")]
    public void CodeThatLeavesItsMethodIsFound(string code)
    {
        Assert.True(Held(code, RuntimeWatch.IsLeft));
    }

    [Theory]
    [InlineData("554157534881ECB8000000488DAC24C800000033C0488945C84881C4B80000005B415F5DC3")]
    [InlineData("554883EC10488D6C2410E903000000CCCCCC4883C4105DC3")]
    [InlineData("55488BECE801000000CCC3")]
    [InlineData("41574C8D9C24A8EBFFFFE80C000000498BE34881C458140000415FC3C3")]
    [InlineData("55488D0D0000000048630481488D15E8FFFFFF4803C2FFE0")]
    [InlineData("55488BECE802000000FFE0C3")]
    [InlineData("488D043EC3")]
    [InlineData("4883EC28E8050000004883C428C3C3")]
    [InlineData("50E8050000004883C408C3C3")]
    [InlineData("4157534889F8E8040000005B415FC34889377501C3C3")]
    [InlineData("415441545B4183EC08415CC3")]
    [InlineData("55534881EC80000000488D65F85B5DC3")]
    public void CodeThatStaysInItsMethodIsNotFound(string code)
    {
        Assert.False(Held(code, RuntimeWatch.IsLeft));
    }

    [Theory]
    [InlineData("4889110F1F0048B8F0F0F0F0F0F0F0F048C1E90B803C01FF7502F3C3C60401FFC3")]
    [InlineData("488B0E48890F7502EB0190C3")]
    public void StoringHelperOfWindowsMayBeCalledWithTheStackOutOfLine(string helper)
    {
        Assert.False(Held(CallOutOfLine + helper, RuntimeWatch.IsLeft));
    }

    [Theory]
    [InlineData("4833C9488911C3")]
    [InlineData("48894110C3")]
    [InlineData("488911FFE0")]
    public void HelperThatStoresElsewhereOrGoesOnIsFound(string helper)
    {
        Assert.True(Held(CallOutOfLine + helper, RuntimeWatch.IsLeft));
    }

    [Theory]
    [InlineData("C5F877", 3)]
    [InlineData("C4E2F1F7C2", 5)]
    [InlineData("62F17C48104601", 7)]
    [InlineData("66C745F80100", 6)]
    [InlineData("48C745F801000000", 8)]
    [InlineData("48B80102030405060708", 10)]
    [InlineData("F7450801000000", 7)]
    [InlineData("F75508", 3)]
    [InlineData("488B0425F8000000", 8)]
    [InlineData("660F1F840000000000", 9)]
    [InlineData("660F3A0FC108", 6)]
    [InlineData("64488B042500000000", 9)]
    public void AnInstructionHasItsSize(string code, int size)
    {
        Assert.Equal(size, Held(code, at => MachineCode.SizeOf(MachineCode.Read(at))));
    }

    [Fact]
    public void MemoryTheRuntimeDidNotNameIsFound()
    {
        if (!OperatingSystem.IsLinux()) return;

        const int ReadAndRun = 5;
        const int PrivateWithoutFile = 0x22;
        var clean = RuntimeWatch.Mapped(Hash);
        var held = MapMemory(0, 4096, ReadAndRun, PrivateWithoutFile, -1, 0);
        try
        {
            Assert.NotEqual(clean, RuntimeWatch.Mapped(Hash));
        }
        finally
        {
            UnmapMemory(held, 4096);
        }
    }

    [Fact]
    public void LibraryHasNoExpectedAssemblies()
    {
        var module = ModuleDefinition.FromFile(typeof(ExpectedAssemblies).Assembly.Location);

        Assert.Null(ExpectedAssemblies.Of(module));
    }

    // The helper checks the limits of the collector's memory and jumps through a cell to the helper that stores there.
    [Theory]
    [InlineData("488D0500000000483B387212488D0500000000483B387306FF2504000000488937C3", true)]
    [InlineData("488D3D00000000483B387212488D0500000000483B387306FF2504000000488937C3", false)]
    public void CheckingHelperOfLinuxMayBeCalledWithTheStackOutOfLine(string helper, bool isKnown)
    {
        const string Stores = "488937C3";
        var cell = (CallOutOfLine.Length + helper.Length) / 2;

        Assert.Equal(
            !isKnown,
            Held(
                CallOutOfLine + helper + "0000000000000000" + Stores,
                at =>
                {
                    Marshal.WriteIntPtr(at + cell, at + cell + IntPtr.Size);

                    return RuntimeWatch.IsLeft(at);
                }));
    }

    // The code saves three registers and allocates 96 bytes and then saves a wide register as Windows requires. The
    // other cases have a frame on Linux that starts far from the end of the stack.
    [Theory]
    [InlineData("5756534883EC60C5F82974245033C0", "190D06000D68050007B2033002600170", true)]
    [InlineData("5756534883EC58C5F82974245033C0", "190D06000D68050007B2033002600170", false)]
    [InlineData("5756534883EC60C5F82974245033C0", "190D06000D68050007A2033002600170", false)]
    [InlineData("554881ECE0010000488DAC24E0010000", "191006F5100B1E00000008013C000150", true)]
    [InlineData("554881ECE0010000488DAC24E0010000", "191006F5100B1E00000008013D000150", false)]
    public void OnlyWhatTakesRoomIsCounted(string code, string described, bool isSame)
    {
        // The record has the part count, the start and end of the first part and the position of the description.
        const string Record = "01000000000000000F00000020000000";

        var laid = code.PadRight(32, '0') + Record + described;

        Assert.Equal(isSame, Held(laid, at => RuntimeWatch.OpensAsDescribed(at, at + 16)));
    }

    private static long Named(string name)
    {
        return (long)name.Aggregate(0UL, (hash, letter) => RuntimeWatch.Mix(hash, letter));
    }

    // What follows the code is an instruction no compiled method has.
    private static T Held<T>(string code, Func<nint, T> look)
    {
        const int Behind = 16;
        var bytes = Convert.FromHexString(code);
        var held = Marshal.AllocHGlobal(bytes.Length + Behind);
        try
        {
            for (var at = 0; at < bytes.Length + Behind; at++)
                Marshal.WriteByte(held + at, at < bytes.Length ? bytes[at] : (byte)0xF4);

            return look(held);
        }
        finally
        {
            Marshal.FreeHGlobal(held);
        }
    }

    [DllImport("libc", EntryPoint = "mmap")]
    private static extern nint MapMemory(nint address, nint size, int rights, int flags, int file, nint offset);

    [DllImport("libc", EntryPoint = "munmap")]
    private static extern int UnmapMemory(nint address, nint size);
}
