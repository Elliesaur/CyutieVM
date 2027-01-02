using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Names the host calls an emitted reader makes to the written primitives an artifact keeps.</summary>
internal static class AlgorithmPrimitives
{
    /// <summary>Returns one value of the digest of a run of bytes under the key of an ordinal.</summary>
    public const string KeyedDigest = "keyed-digest";

    /// <summary>Unmasks a run of bytes in place under a key and returns how many bytes it unmasked.</summary>
    public const string KeyedMask = "keyed-mask";

    /// <summary>Returns one value of the key a candidate derives at the work factor this build pays.</summary>
    public const string DerivedKey = "derived-key";

    private static readonly MeaningType Word = new(64, false, false, false);

    public static IReadOnlyList<ApiMethod> Every { get; } =
    [
        new ApiMethod(KeyedDigest, true, Word, [MeaningType.Reference, Word]),
        new ApiMethod(KeyedMask, true, Word, [MeaningType.Reference, Word]),
        new ApiMethod(DerivedKey, true, Word, [MeaningType.Reference, Word])
    ];

    public static ApiMethod Declare(IEngineTarget target, string name)
    {
        var shape = Shaped(name);

        return target.DeclareHostCall(shape.Name, shape.Result, shape.Parameters);
    }

    /// <summary>Returns a primitive and declares it if nothing else in the engine did.</summary>
    public static ApiMethod Use(IEngineTarget target, string name)
    {
        return target.HostCalls.FirstOrDefault(call => string.Equals(call.Name, name, StringComparison.Ordinal))
               ?? Declare(target, name);
    }

    public static ApiMethod Shaped(string name)
    {
        foreach (var hostCall in Every)
            if (string.Equals(hostCall.Name, name, StringComparison.Ordinal))
                return hostCall;

        throw new EmissionException($"No written primitive an artifact keeps is called '{name}'.");
    }
}
