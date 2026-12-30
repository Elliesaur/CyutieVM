using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Crypto;
using CyutieVM.Core.Vm.Dispatch;
using CyutieVM.Core.Vm.Syscalls;

using CyutieVM.Core.Compile.Describing;

namespace CyutieVM.Core.Compile.Regions;

internal sealed class ProgramContainer
{
    private readonly RegionChain? _chain;

    private readonly bool[]? _chainFlags;

    private readonly IReadOnlyList<string> _constants;

    private readonly CompileOptions _options;

    private readonly IReadOnlyList<int> _regions;

    private readonly bool[]? _renewable;

    private readonly IReadOnlyList<int> _secret;

    private readonly Instruction[] _semantic;

    private readonly ulong _wireSeed;

    internal ProgramContainer(
        CompileOptions options, Instruction[] semantic, IReadOnlyList<int> regions,
        IReadOnlyList<string> constants, RegionChain? chain, IReadOnlyList<int> secret)
    {
        _options = options;
        _semantic = semantic;
        _regions = regions;
        _constants = constants;
        _chain = chain;
        _secret = secret;

        // A shape stops on an unsigned test against the region's span. Region starts have to rise or the variant loops
        // forever or reads past the program without any visible failure.
        for (var i = 1; i < _regions.Count; i++)
            if (_regions[i] <= _regions[i - 1])
                throw new NotSupportedException(
                    $"Region {i} of this program begins at {_regions[i]} and region {i - 1} begins at "
                    + $"{_regions[i - 1]}. Region starts must rise because a shape cannot leave a region whose span is "
                    + "zero or negative.");

        // An unprotected build uses zero. The runtime derives this seed from the material in the stub. An overridden
        // seed changes the program but never the key of the pool.
        _wireSeed = options.EnableProtection ? options.Keys.DiversificationSeed : 0UL;

        _chainFlags = chain?.ChainFlags();
        _renewable = options.Metamorphic ? chain?.Renewable() : null;
    }

    internal int Regions => _regions.Count;

    internal int GuardedCount => _secret.Count;

    /// <summary>
    ///     Gets the program index of each method this build's secret guards in the order they were named.
    /// </summary>
    internal IReadOnlyList<int> GuardedPrograms { get; init; } = [];

    internal IReadOnlyList<long[]?> Runs { get; init; } = [];

    internal byte[] Write(Reading reading)
    {
        // The page in resolves the dispatch encoding before the slot. Writing runs in reverse with the substitution
        // first.
        var substituted = SlotSubstitutionEncoder.Encode(_semantic, _regions, _wireSeed, reading);
        var emitted = _options.EnableProtection
            ? KeyedDispatchEncoder.Encode(
                substituted, _regions, KeyedDispatch.FromSeed(_options.Seed, KeyedDispatch.DefaultTableCount))
            : substituted;

        return _options.StagesRegions
            ? Blob.SerializeEncrypted(
                emitted.Length, 0, _regions, EncryptBodies(emitted), _constants, _wireSeed,
                _chainFlags, _secret, _options.SecretRounds, _renewable, Runs)
            : Blob.Serialize(emitted, 0, _regions, _constants, _wireSeed, Runs);
    }

    private IReadOnlyList<byte[]> EncryptBodies(Instruction[] code)
    {
        var keys = _chain?.RollingKeys(_options.Seed);
        var derived = _secret.Count > 0 && _options.Secret is { } text
            ? SecretDerivation.Derive(
                SecretService.Message([.. text.Select(character => (long)character)]),
                SecretService.SaltOf(_options.Keys.DiversificationSeed), _options.SecretRounds)
            : null;

        var blocks = new byte[_regions.Count][];
        for (var i = 0; i < _regions.Count; i++)
        {
            var start = _regions[i];
            var end = i + 1 < _regions.Count ? _regions[i + 1] : code.Length;

            // A guarded region is written under a key derived from the secret. Its ordinal is its position in the
            // guarded set. That can differ from its index and the run counts the set the same way.
            var ordinal = derived is null ? -1 : IndexIn(_secret, i);
            var key = ordinal >= 0
                ? SecretService.KeyOf(derived!, ordinal)
                : keys is not null
                    ? keys[i]
                    : DispatchStateDescription.RegionKey(_options.Seed, i);

            blocks[i] = RollingBlockEncryption.EncryptBlock(
                code.AsSpan(start, end - start), key, _options.Seed);
        }

        return blocks;
    }

    private static int IndexIn(IReadOnlyList<int> secret, int region)
    {
        for (var position = 0; position < secret.Count; position++)
            if (secret[position] == region)
                return position;

        return -1;
    }
}
