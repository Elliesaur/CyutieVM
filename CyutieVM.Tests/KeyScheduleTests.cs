using CyutieVM.Core;
using Xunit;

namespace CyutieVM.Tests;

public sealed class KeyScheduleTests
{
    private static readonly string[] Purposes =
    [
        "anti-debug/odd/v1", "anti-debug/draw/v1", "own-bodies/v1", "names/v1", "fallbacks"
    ];

    [Fact]
    public void SameMarkAndNonceGiveSameKeys()
    {
        var first = KeySchedule.Reproducible("licensee"u8.ToArray(), Nonce(0));
        var second = KeySchedule.Reproducible("licensee"u8.ToArray(), Nonce(0));

        foreach (var purpose in Purposes)
            Assert.Equal(first.Subkey(purpose, 32), second.Subkey(purpose, 32));

        Assert.Equal(first.DiversificationSeed, second.DiversificationSeed);
    }

    [Fact]
    public void FlippingAnyNonceBitChangesEveryKey()
    {
        var before = KeySchedule.Reproducible("licensee"u8.ToArray(), Nonce(0));

        for (var bit = 0; bit < 64; bit++)
        {
            var after = KeySchedule.Reproducible("licensee"u8.ToArray(), Nonce(1UL << bit));

            foreach (var purpose in Purposes)
                Assert.NotEqual(before.Subkey(purpose, 32), after.Subkey(purpose, 32));

            Assert.NotEqual(before.DiversificationSeed, after.DiversificationSeed);
        }
    }

    [Fact]
    public void LicenseeChangesEveryKey()
    {
        var before = KeySchedule.Reproducible("licensee"u8.ToArray(), Nonce(0));
        var after = KeySchedule.Reproducible("licensef"u8.ToArray(), Nonce(0));

        foreach (var purpose in Purposes)
            Assert.NotEqual(before.Subkey(purpose, 32), after.Subkey(purpose, 32));
    }

    private static byte[] Nonce(ulong bits)
    {
        return BitConverter.GetBytes(0x1B2C3D4E5F607182UL ^ bits);
    }
}
