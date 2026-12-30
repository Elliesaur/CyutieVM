using CyutieVM.Core.Vm.Blocks;
using CyutieVM.Core.Vm.Dispatch;

namespace CyutieVM.Core.Vm.TinyVm;

/// <summary>Writes one region of a program into the image an interpreter reads it from.</summary>
internal sealed class Materialiser
{
    /// <summary><c>null</c> for a program in the clear.</summary>
    internal readonly RollingBlockEncryption? Decryptor;

    /// <summary>The regions a run binds in key expansion order.</summary>
    internal readonly int[] SecretRegions;

    internal readonly int SecretRounds;

    internal readonly long[] Tables;
    private readonly int[] _destinationOffsets;
    private readonly long[] _destinationLiterals;

    private readonly HeaderLayout _header;

    /// <summary>Where the interpreter reading this image expects each field of a value.</summary>
    private readonly LaneLayout _lanes;

    private readonly KeyedDispatch? _map;

    private readonly int[] _starts;

    private readonly int[] _singleDestinationOffset;
    private readonly long[] _singleDestinationLiteral;
    private readonly int[] _sourceOffsets;
    private readonly int[] _singleSourceOffset;
    private readonly long[] _singleSourceLiteral;
    private readonly long[] _sourceLiterals;

    /// <summary>Kept between entries to avoid an allocation on each entry.</summary>
    private byte[]? _plain;

    private readonly long[] _singleWord;

    private readonly long[] _words;
    private ulong _rollingKey;

    /// <summary>-1 if no region is in the image.</summary>
    private int _currentRegion = -1;

    private bool _bandsComplete;

    private ulong _entryKey;

    private ulong _exitKey;

    private int _bindCount;

    private long _currentImage;

    /// <summary>
    ///     Loads a program and leaves every region as stored in the blob. A seed of zero means it is in the clear.
    /// </summary>
    internal Materialiser(
        byte[] blob, ulong seed, HeaderLayout header, RollingBlockEncryption? held = null)
    {
#if VMGUARDS
        if (blob is null) throw new ArgumentNullException(nameof(blob));
#endif

        _header = header;

        _map = seed == 0 ? null : KeyedDispatch.FromSeed(seed, KeyedDispatch.DefaultTableCount);
        _lanes = LaneLayout.FromSeed(seed);

        var loaded = BlobLoader.LoadFlat(blob, seed, _map, _lanes);

        _words = loaded.Words;
        _destinationOffsets = loaded.DestinationOffsets;
        _sourceOffsets = loaded.SourceOffsets;
        _destinationLiterals = loaded.DestinationLiterals;
        _sourceLiterals = loaded.SourceLiterals;

        // Keep this an array. A collection expression over the interface would create a list type and the injected copy
        // would pull this assembly into the artifact.
        Regions = loaded.Regions is { Count: > 0 } ? loaded.Regions : new int[1];
        _starts = new int[Regions.Count];
        for (var at = 0; at < _starts.Length; at++) _starts[at] = Regions[at];

        Decryptor = held ?? (loaded.EncryptedBlocks is null
            ? null
            : RollingBlockEncryption.OverRegions(
                loaded.EncryptedBlocks, seed, loaded.Chained!, loaded.Renewable));

        _singleWord = new long[1];
        _plain = null;
        _singleDestinationOffset = new int[1];
        _singleSourceOffset = new int[1];
        _singleDestinationLiteral = new long[1];
        _singleSourceLiteral = new long[1];

        Tables = Key.BuildTables(seed, Key.TableCount);

        Entry = loaded.Entry;
        Constants = loaded.Constants;
        SecretRegions = loaded.Secret.Regions;
        SecretRounds = loaded.Secret.Rounds;
    }

    private Materialiser(Materialiser source)
    {
        Decryptor = source.Decryptor;
        SecretRegions = source.SecretRegions;
        SecretRounds = source.SecretRounds;
        Tables = source.Tables;
        Regions = source.Regions;
        _starts = source._starts;
        Entry = source.Entry;
        Constants = source.Constants;

        _header = source._header;
        _lanes = source._lanes;
        _map = source._map;
        _destinationOffsets = source._destinationOffsets;
        _destinationLiterals = source._destinationLiterals;
        _sourceOffsets = source._sourceOffsets;
        _sourceLiterals = source._sourceLiterals;
        _words = source._words;

        _singleWord = new long[1];
        _singleDestinationOffset = new int[1];
        _singleSourceOffset = new int[1];
        _singleDestinationLiteral = new long[1];
        _singleSourceLiteral = new long[1];
        _plain = null;
        _currentRegion = -1;
    }

    internal int Entry { get; }

    internal byte[][] Constants { get; }

    internal int Count => _words.Length;

    /// <summary>Gets where each of the program's regions begins.</summary>
    internal IReadOnlyList<int> Regions { get; }

    /// <summary>Creates a materialiser over the same program with its own decode state.</summary>
    internal Materialiser Fork()
    {
        return new Materialiser(this);
    }

    /// <summary>
    ///     Writes the region containing one position into an image. Returns its first instruction in the high half and
    ///     one past its last in the low half or -1 if no region contains the position.
    /// </summary>
    internal long WriteRegion(Space space, long image, long origin, int position)
    {
#if VMGUARDS
        if (space is null) throw new ArgumentNullException(nameof(space));
#endif
        if (position < 0 || position >= _words.Length) return -1;

        var region = RegionSearch.Find(_starts, position);
        var lo = _starts[region];
        var hi = region + 1 < _starts.Length ? _starts[region + 1] : _words.Length;

        if (position < lo || position >= hi) return -1;

        // The word encoding is keyed on the region index and not on the bounds. A body sent to a region that another
        // body fetched reads its end from the image.
        space.Store(image + _header.CellOf(Image.RegionIndex), region);
        space.Store(image + _header.CellOf(Image.RegionEnd), ((long)lo << 32) | (uint)hi);

        // A region still in the image need not be written again. The rolling key still has to advance.
        if (AreBandsWritten(region, image))
        {
            _rollingKey = _exitKey;

            return ((long)lo << 32) | (uint)hi;
        }

        // The band bases of an image are addresses in its reader's space. This writes from outside every space and must
        // add the origin to each.
        var wordsBase = origin + space.Load(image + _header.CellOf(Image.WordsBase));
        var destinationOffsetsBase = origin + space.Load(image + _header.CellOf(Image.DestinationOffsetsBase));
        var sourceOffsetsBase = origin + space.Load(image + _header.CellOf(Image.SourceOffsetsBase));
        var destinationLiteralsBase = origin + space.Load(image + _header.CellOf(Image.DestinationLiteralsBase));
        var sourceLiteralsBase = origin + space.Load(image + _header.CellOf(Image.SourceLiteralsBase));

        // The previous region is erased to keep only the running region in the image.
        if (_currentRegion >= 0 && _currentRegion != region && _currentImage == image)
        {
            var was = _starts[_currentRegion];
            var until = _currentRegion + 1 < _starts.Length ? _starts[_currentRegion + 1] : _words.Length;
            for (var at = was; at < until && at < _words.Length; at++)
            {
                space.Store(wordsBase + at, 0);
                space.Store(destinationOffsetsBase + at, 0);
                space.Store(sourceOffsetsBase + at, 0);
                space.Store(destinationLiteralsBase + at, 0);
                space.Store(sourceLiteralsBase + at, 0);
            }
        }

        _currentRegion = region;
        _currentImage = image;
        _bandsComplete = false;
        _entryKey = _rollingKey;

        ReadOnlyMemory<byte> handed = default;
        var staged = 0;
        if (Decryptor is not null)
        {
            var roll = _rollingKey;
            handed = Decryptor.EnterBlock(region, ref roll, ref _plain);
            _rollingKey = roll;
            staged = BlobLoader.ReadRegionCount(handed.Span);
        }

        var block = handed.Span;
        var cursor = BlobLoader.FirstInstruction;
        for (var at = 0; at < hi - lo && lo + at < _words.Length; at++)
        {
            long word;
            int destinationOffset;
            int sourceOffset;
            long destinationLiteral;
            long sourceLiteral;

            if (Decryptor is null)
            {
                word = _words[lo + at];
                destinationOffset = _destinationOffsets[lo + at];
                sourceOffset = _sourceOffsets[lo + at];
                destinationLiteral = _destinationLiterals[lo + at];
                sourceLiteral = _sourceLiterals[lo + at];
            }
            else
            {
                // Decoding one instruction at a time keeps the decode buffers from ever containing the whole region.
                if (at < staged)
                    cursor = BlobLoader.ReadRegionInstruction(
                        block, cursor, _lanes, _map, region, at, _singleWord, _singleDestinationOffset, _singleSourceOffset, _singleDestinationLiteral, _singleSourceLiteral, 0);

                word = _singleWord[0];
                destinationOffset = _singleDestinationOffset[0];
                sourceOffset = _singleSourceOffset[0];
                destinationLiteral = _singleDestinationLiteral[0];
                sourceLiteral = _singleSourceLiteral[0];

                _singleWord[0] = 0;
                _singleDestinationOffset[0] = 0;
                _singleSourceOffset[0] = 0;
                _singleDestinationLiteral[0] = 0;
                _singleSourceLiteral[0] = 0;
            }

            // The stored word needs no translation because the container is written for the body that reads it.
            space.Store(wordsBase + lo + at, word);
            space.Store(destinationOffsetsBase + lo + at, destinationOffset);
            space.Store(sourceOffsetsBase + lo + at, sourceOffset);
            space.Store(destinationLiteralsBase + lo + at, destinationLiteral);
            space.Store(sourceLiteralsBase + lo + at, sourceLiteral);
        }

        // Releasing the block leaves no readable region behind.
        if (handed.Length > 0) Decryptor!.ReleaseBlock(handed);

        _bandsComplete = true;
        _exitKey = _rollingKey;
        _bindCount = Decryptor?.BindCount ?? 0;

        return ((long)lo << 32) | (uint)hi;
    }

    private bool AreBandsWritten(int region, long image)
    {
        if (!_bandsComplete || _currentRegion != region || _currentImage != image) return false;
        if (Decryptor is null) return true;
        if (Decryptor.Renews[region] || _bindCount != Decryptor.BindCount) return false;

        return Decryptor.OwnKey[region] || _entryKey == _rollingKey;
    }
}
