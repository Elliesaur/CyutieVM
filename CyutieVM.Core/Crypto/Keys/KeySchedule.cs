using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using CyutieVM.Core.Crypto.Keys;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Crypto.Watermark;

namespace CyutieVM.Core;

/// <summary>Derives every key and seed of one compile from a mark and a per-build secret.</summary>
public sealed class KeySchedule
{
    /// <summary>Gets the leading bytes of the published watermark.</summary>
    public static ReadOnlySpan<byte> Signature => "cyutie~\0"u8;

    private readonly KeyBinding _binding;
    private readonly byte[] _buildKey;
    private readonly byte[] _buildSecret;
    private readonly ConcurrentDictionary<(string Purpose, int Length), byte[]> _cache = new();
    private readonly IKdf _kdf;

    /// <summary>Builds the schedule rooted at <paramref name="mark" />.</summary>
    /// <param name="mark">The watermark the schedule is rooted at.</param>
    /// <param name="buildSecret">The per-build secret the build key derives from.</param>
    /// <param name="kdf">The key derivation function used for all derivations.</param>
    public KeySchedule(Mark mark, ReadOnlySpan<byte> buildSecret, IKdf kdf)
    {
        if (mark is null) throw new ArgumentNullException(nameof(mark));
        if (kdf is null) throw new ArgumentNullException(nameof(kdf));

        Mark = mark;
        _kdf = kdf;
        _binding = new KeyBinding(kdf);
        _buildSecret = buildSecret.ToArray();
        _buildKey = _binding.DeriveBuildKey(buildSecret, mark);

        DiversificationSeed = BinaryPrimitives.ReadUInt64LittleEndian(Subkey("seed/v1", 8));
    }

    /// <summary>Gets the watermark this schedule is rooted at.</summary>
    public Mark Mark { get; }

    /// <summary>Gets the fast diversification seed.</summary>
    public ulong DiversificationSeed { get; }

    /// <summary>The fixed schedule every unconfigured compile uses.</summary>
    public static KeySchedule Development { get; } = new(
        new Mark
        {
            LicenseeId = "cyutievm-development"u8.ToArray(),
            BuildNonce = new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07 }
        },
        Enumerable.Repeat((byte)0x2A, 32).ToArray(),
        new HkdfSha256());

    /// <summary>The key that picks which e-class member the hardening extractor takes at this site.</summary>
    internal byte[] ExtractionDiversifier(SiteId site)
    {
        return Subkey($"extract/v1:{site}", 32);
    }

    internal byte[] ExtractionDiversifier(SiteId site, int variant)
    {
        return variant == 0 ? ExtractionDiversifier(site) : Subkey($"extract/v1:{site}/{variant}", 32);
    }

    /// <summary>The key that picks among equivalent lowering rules at this site.</summary>
    internal byte[] SelectionVarietyKey(SiteId site)
    {
        return Subkey($"select/v1:{site}", 32);
    }

    internal byte[] EqualityMixerKey(SiteId site)
    {
        return Subkey($"eqmix/v1:{site}", 32);
    }

    internal byte[] EncodingKey(SiteId site)
    {
        return Subkey($"encode/v1:{site}", 32);
    }

    /// <summary>The execution-path key expected on entry to this site.</summary>
    internal byte[] PathKey(SiteId site)
    {
        return Subkey($"pathkey/v1:{site}", 32);
    }

    internal byte[] Subkey(string purpose, int length)
    {
        return _cache.GetOrAdd((purpose, length), k => _binding.DeriveSubkey(_buildKey, k.Purpose, k.Length));
    }

    internal KeySchedule ForLevel(int level)
    {
        if (level < 1) throw new ArgumentOutOfRangeException(nameof(level), level, "Level 0 is the build's own.");

        var purpose = $"level/{level}/v1";

        return new KeySchedule(
            new Mark { LicenseeId = Mark.LicenseeId, BuildNonce = Subkey(purpose + "/nonce", 16) },
            Subkey(purpose + "/secret", 32),
            _kdf);
    }

    /// <summary>Encodes the mark and secret of this schedule for a runtime to rebuild it.</summary>
    /// <returns>The mark's canonical encoding followed by the length-prefixed build secret.</returns>
    public byte[] ToPortable()
    {
        var salt = Mark.ToSalt();
        var result = new byte[salt.Length + 4 + _buildSecret.Length];
        salt.CopyTo(result, 0);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(salt.Length), _buildSecret.Length);
        _buildSecret.CopyTo(result, salt.Length + 4);

        return result;
    }

    /// <summary>Rebuilds a schedule from the material <see cref="ToPortable" /> wrote.</summary>
    /// <param name="portable">The encoded material.</param>
    /// <returns>The schedule rooted at that mark and secret.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="portable" /> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Occurs when the encoding is truncated or malformed.</exception>
    public static KeySchedule FromPortable(byte[] portable)
    {
        // Must stay in step with how Vm.SeedRecovery parses the two length prefixes.

        if (portable is null) throw new ArgumentNullException(nameof(portable));

        var mark = Mark.FromSalt(portable, out var consumed);
        if (portable.Length < consumed + 4)
            throw new ArgumentException("The encoded material ends before its build secret.", nameof(portable));

        var length = BinaryPrimitives.ReadInt32BigEndian(portable.AsSpan(consumed));
        if (length < 0 || portable.Length != consumed + 4 + length)
            throw new ArgumentException("The build secret's length does not match what follows it.",
                nameof(portable));

        return new KeySchedule(mark, portable.AsSpan(consumed + 4, length), new HkdfSha256());
    }

    /// <summary>Creates a schedule fully determined by the licensee and the nonce.</summary>
    /// <param name="licenseeId">The stable identifier of the licensee the build is issued to.</param>
    /// <param name="buildNonce">The nonce this build is issued under.</param>
    /// <returns>A schedule that depends only on its two arguments.</returns>
    public static KeySchedule Reproducible(
        ReadOnlyMemory<byte> licenseeId, ReadOnlyMemory<byte> buildNonce)
    {
        var mark = new Mark { LicenseeId = licenseeId, BuildNonce = buildNonce };
        var kdf = new HkdfSha256();

        return new KeySchedule(
            mark,
            kdf.Derive(mark.ToSalt(), [], "cyutievm/reproducible-build-secret/v1"u8, 32),
            kdf);
    }

    /// <summary>Creates a schedule with a fresh random nonce.</summary>
    /// <param name="licenseeId">The stable identifier of the licensee the build is issued to.</param>
    /// <returns>A fresh schedule for a real build.</returns>
    public static KeySchedule ForNewBuild(ReadOnlyMemory<byte> licenseeId)
    {
        return Reproducible(licenseeId, RandomNumberGenerator.GetBytes(16));
    }
}
