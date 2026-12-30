namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Describes which programs a build's secret seals and the secret their numbers are staged under.</summary>
internal sealed class LockedPrograms
{
    public LockedPrograms(string secret, IReadOnlyList<int> programs)
    {
        Secret = secret;
        Programs = programs;

        HashSet<int> stated = [];
        foreach (var program in programs)
            if (!stated.Add(program))
                throw new ArgumentException(
                    $"Program {program} is sealed twice but a part is staged under one key.", nameof(programs));
    }

    public static LockedPrograms None { get; } = new(string.Empty, []);

    public string Secret { get; }

    /// <summary>
    /// Gets the position of every program the secret seals in the order of the parts they are staged as.
    /// </summary>
    public IReadOnlyList<int> Programs { get; }

    /// <summary>
    /// Returns the part one program's numbers are staged as. <c>null</c> means the secret does not seal it.
    /// </summary>
    public int? PartOf(int program)
    {
        for (var part = 0; part < Programs.Count; part++)
            if (Programs[part] == program)
                return part;

        return null;
    }
}
