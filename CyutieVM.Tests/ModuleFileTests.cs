using System.Buffers.Binary;
using System.Runtime.InteropServices;
using CyutieVM.Core.Vm;
using Xunit;

namespace CyutieVM.Tests;

// A library with one code section that is laid out as the Windows loader does it and then moved.
public sealed class ModuleFileTests : IDisposable
{
    private const int Header = 0x1000;
    private const int Code = 0x2000;
    private const int Size = 200000;
    private const long Preferred = 0x180000000;

    // The second address goes across the end of the first 65536 bytes that are compared.
    private static readonly int[] Addresses = [64, 65532, Size - 8];

    private readonly string _path = Path.GetTempFileName();
    private readonly byte[] _memory = GC.AllocateArray<byte>(Code + Size, true);

    public ModuleFileTests()
    {
        var file = new byte[Header + Size];
        for (var at = Header; at < file.Length; at++) file[at] = (byte)(at * 7 + (at >> 8));

        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x3C), 0x80);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(0x80 + 6), 1);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(0x80 + 20), 240);
        BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(0x80 + 24), 0x20B);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(0x80 + 48), Preferred);
        var section = file.AsSpan(0x80 + 24 + 240);
        BinaryPrimitives.WriteInt32LittleEndian(section.Slice(8), Size);
        BinaryPrimitives.WriteInt32LittleEndian(section.Slice(12), Code);
        BinaryPrimitives.WriteInt32LittleEndian(section.Slice(16), Size);
        BinaryPrimitives.WriteInt32LittleEndian(section.Slice(20), Header);
        BinaryPrimitives.WriteInt32LittleEndian(section.Slice(36), 0x60000020);
        foreach (var address in Addresses)
            BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(Header + address), Preferred + address);

        File.WriteAllBytes(_path, file);
        file.AsSpan(Header).CopyTo(_memory.AsSpan(Code));
        foreach (var address in Addresses)
            BinaryPrimitives.WriteInt64LittleEndian(_memory.AsSpan(Code + address), Start + address);
    }

    private long Start => (long)Marshal.UnsafeAddrOfPinnedArrayElement(_memory, 0);

    [Fact]
    public void CodeWhoseAddressesWereMovedIsTheSame()
    {
        Assert.True(IsSame());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(66)]
    [InlineData(65527)]
    [InlineData(65534)]
    [InlineData(65541)]
    [InlineData(Size - 1)]
    public void OneChangedByteIsFound(int place)
    {
        _memory[Code + place] ^= 1;

        Assert.False(IsSame());
    }

    public void Dispose()
    {
        File.Delete(_path);
    }

    private bool IsSame()
    {
        using var file = File.OpenHandle(_path);

        return new ModuleFile(file).HasCodeAt(Start);
    }
}
