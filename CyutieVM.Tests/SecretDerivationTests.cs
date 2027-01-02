using CyutieVM.Core.Vm.Crypto;
using Xunit;

namespace CyutieVM.Tests;

// The expected values come from Python's hashlib.
public sealed class SecretDerivationTests
{
    [Theory]
    [InlineData(0, "69217a3079908094", "48a8997da407876b")]
    [InlineData(1, "e34d74dbaf4ff4c6", "40d15fee7c328830")]
    [InlineData(64, "b09537398e20f8cd", "c49987ad12107bd3")]
    [InlineData(65, "8936ffcf32a15744", "5635827e6920e086")]
    [InlineData(200, "4954f84ca29ed067", "bb92cc4c381245c0")]
    public void DigestIsBlake2s(int length, string plain, string keyed)
    {
        var message = Enumerable.Range(0, length).Select(at => (byte)(at * 7)).ToArray();
        var key = Enumerable.Range(0, 32).Select(at => (byte)at).ToArray();

        Assert.StartsWith(plain, Convert.ToHexStringLower(Blake2s.Digest(message)), StringComparison.Ordinal);
        Assert.StartsWith(keyed, Convert.ToHexStringLower(Blake2s.Digest(message, key)), StringComparison.Ordinal);
    }

    [Fact]
    public void SecretGivesTheSameKeyEverywhere()
    {
        var derived = SecretDerivation.Derive("open sesame"u8.ToArray(), "12345678"u8.ToArray(), 300);

        Assert.Equal(
            "58fa7d65e58cad3db9f656cd2995d50f6ab0f3c24a5511be623a9d243c2313aa", Convert.ToHexStringLower(derived));
        Assert.Equal(
            "29d778bac4f5a84e278b5edb37734a0dcb61e426d7560e34ef583870f2f00bd24a742179ca8741a7",
            Convert.ToHexStringLower(SecretDerivation.Expand(derived, "part"u8.ToArray(), 40)));
    }
}
